using System;
using System.Collections.Generic;
using System.Linq;
using Sandbox;

namespace UnionBank;

/// <summary>Fichiers de l'hôte, dans data/union-bank/.</summary>
public sealed class BankStorage : IBankJournal, ILaunderStore
{
	const string Root = "union-bank";
	sealed class History { public List<BankEntry> Entries { get; set; } = new(); }
	sealed class JobFile { public LaunderJob Job { get; set; } }

	readonly Func<BankSettings> _settings;
	public BankStorage( Func<BankSettings> settings ) => _settings = settings;

	public static BankSettings LoadSettings()
	{
		var path = $"{Root}/config.json";
		FileSystem.Data.CreateDirectory( Root );
		if ( !FileSystem.Data.FileExists( path ) )
		{
			var defaults = new BankSettings();
			FileSystem.Data.WriteAllText( path, Json.Serialize( defaults ) );
			return defaults;
		}
		try
		{
			var settings = Json.Deserialize<BankSettings>( FileSystem.Data.ReadAllText( path ) );
			if ( settings != null ) return settings.Normalize();
		}
		catch ( Exception e ) { Log.Error( $"[Union Bank] config.json illisible : {e.Message}" ); }
		Log.Error( "[Union Bank] Réglages par défaut utilisés ; le fichier n'est pas écrasé." );
		return new BankSettings();
	}

	// Chaque fichier garde une copie .bak : une écriture interrompue ne fait pas tout perdre.
	static bool TryRead<T>( string path, out T value ) where T : class
	{
		value = null;
		bool found = false;
		foreach ( var candidate in new[] { path, path + ".bak" } )
		{
			if ( !FileSystem.Data.FileExists( candidate ) ) continue;
			found = true;
			try
			{
				value = Json.Deserialize<T>( FileSystem.Data.ReadAllText( candidate ) );
				if ( value != null ) return true;
			}
			catch ( Exception e ) { Log.Warning( $"[Union Bank] {candidate} illisible : {e.Message}" ); }
		}
		return !found;
	}

	static bool Write<T>( string directory, string path, T value )
	{
		try
		{
			FileSystem.Data.CreateDirectory( directory );
			var text = Json.Serialize( value );
			FileSystem.Data.WriteAllText( path, text );
			// Le fichier principal fait foi : signaler un échec ici ferait rendre l'argent d'une opération enregistrée.
			try { FileSystem.Data.WriteAllText( path + ".bak", text ); }
			catch ( Exception e ) { Log.Warning( $"[Union Bank] Copie de secours non écrite ({path}) : {e.Message}" ); }
			return true;
		}
		catch ( Exception e )
		{
			Log.Error( $"[Union Bank] Écriture impossible ({path}) : {e.Message}" );
			return false;
		}
	}

	static string HistoryPath( long steamId ) => $"{Root}/history/{steamId}.json";
	static string JobPath( long steamId ) => $"{Root}/laundering/{steamId}.json";

	public List<BankEntry> Recent( long steamId, int count )
	{
		if ( !TryRead<History>( HistoryPath( steamId ), out var history ) || history == null ) return new();
		return history.Entries.AsEnumerable().Reverse().Take( count ).ToList();
	}

	public bool Save( long steamId, BankEntry entry )
	{
		if ( entry.Status == "A_VERIFIER" )
			Log.Warning( $"[Union Bank] À VÉRIFIER : {entry.Kind} de {entry.Amount} pour {steamId} (réf. {entry.Id})." );
		if ( !TryRead<History>( HistoryPath( steamId ), out var history ) ) return false;
		history ??= new History();
		int index = history.Entries.FindIndex( x => x.Id == entry.Id );
		if ( index >= 0 ) history.Entries[index] = entry;
		else history.Entries.Add( entry );

		// Les entrées à traiter à la main ne sont jamais purgées.
		int limit = _settings().HistorySize;
		for ( int i = 0; history.Entries.Count > limit && i < history.Entries.Count; )
		{
			if ( history.Entries[i].Status is "A_VERIFIER" or "pending" ) i++;
			else history.Entries.RemoveAt( i );
		}
		return Write( $"{Root}/history", HistoryPath( steamId ), history );
	}

	public bool TryGet( long steamId, out LaunderJob job )
	{
		bool ok = TryRead<JobFile>( JobPath( steamId ), out var file );
		job = file?.Job;
		return ok;
	}

	public bool Save( long steamId, LaunderJob job ) =>
		Write( $"{Root}/laundering", JobPath( steamId ), new JobFile { Job = job } );

	// Un dossier fermé est écrit vide : supprimer laisserait le .bak le ressusciter.
	public bool Remove( long steamId ) =>
		Write( $"{Root}/laundering", JobPath( steamId ), new JobFile() );
}
