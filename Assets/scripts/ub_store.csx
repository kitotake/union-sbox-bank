using System;
using System.Linq;
using Sandbox;

/// <summary>
/// Sauvegarde sur le serveur, dans data/union-bank-csx/ : deux copies alternées avec somme de contrôle.
/// Une sauvegarde illisible n'est jamais prise pour une absence de sauvegarde.
/// </summary>
public class UbStore
{
	public const string Root = "union-bank-csx";

	public const string Dealers = Root + "/blanchisseurs.json";
	public const string Journal = Root + "/journal.json";

	static string PathFor( long steamId ) => $"{Root}/accounts/{steamId}.json";

	static ulong Checksum( string value )
	{
		ulong hash = 14695981039346656037UL;
		foreach ( char c in value ) hash = unchecked( (hash ^ c) * 1099511628211UL );
		return hash;
	}

	static UbSaveCopy ReadCopy( string path )
	{
		if ( !FileSystem.Data.FileExists( path ) ) return null;
		try
		{
			var copy = Json.Deserialize<UbSaveCopy>( FileSystem.Data.ReadAllText( path ) );
			if ( copy == null || copy.Data == null || copy.Sequence <= 0 ) return null;
			return Checksum( copy.Data ) == copy.Checksum ? copy : null;
		}
		catch ( Exception ) { return null; }
	}

	static bool AnyCopy( string path ) => FileSystem.Data.FileExists( path + ".0" ) || FileSystem.Data.FileExists( path + ".1" );

	static UbSaveCopy Latest( string path )
	{
		var a = ReadCopy( path + ".0" );
		var b = ReadCopy( path + ".1" );
		if ( a == null ) return b;
		if ( b == null ) return a;
		return a.Sequence >= b.Sequence ? a : b;
	}

	/// <summary>null si la sauvegarde existe mais ne peut pas être lue : la banque refuse alors toute opération.</summary>
	public virtual UbAccount Load( long steamId )
	{
		try
		{
			var path = PathFor( steamId );
			if ( !AnyCopy( path ) ) return new UbAccount { SteamId = steamId };
			var copy = Latest( path );
			var account = copy == null ? null : Json.Deserialize<UbAccount>( copy.Data );
			if ( account != null && account.Version == UbAccount.CurrentVersion && account.SteamId == steamId
				&& account.Dirty >= 0 && account.LaunderPayout >= 0 && account.History != null ) return account;
			Log.Error( $"[Union Bank] Sauvegarde illisible pour {steamId}. Elle n'est pas écrasée." );
		}
		catch ( Exception e ) { Log.Error( $"[Union Bank] Lecture de {steamId} : {e.Message}" ); }
		return null;
	}

	public virtual bool Save( UbAccount account ) => Write( PathFor( account.SteamId ), Json.Serialize( account ) );

	/// <summary>Nombre de comptes enregistrés.</summary>
	public int Count()
	{
		try
		{
			if ( !FileSystem.Data.DirectoryExists( $"{Root}/accounts" ) ) return 0;
			// Deux copies par compte : on compte les noms une seule fois.
			return FileSystem.Data.FindFile( $"{Root}/accounts", "*.json.*" ).Select( x => x.Substring( 0, x.Length - 2 ) ).Distinct().Count();
		}
		catch ( Exception ) { return 0; }
	}

	/// <summary>Le fichier existe-t-il, lisible ou non ?</summary>
	public bool Exists( string path ) => AnyCopy( path );

	/// <summary>null si le fichier n'existe pas ou si ses deux copies sont illisibles : voir Exists.</summary>
	public string Read( string path )
	{
		var copy = Latest( path );
		return copy == null ? null : copy.Data;
	}

	/// <summary>true seulement si la nouvelle copie a été relue et vérifiée.</summary>
	public virtual bool Write( string path, string data )
	{
		string destination = null;
		try
		{
			var previous = Latest( path );
			if ( previous == null && AnyCopy( path ) ) return false;
			FileSystem.Data.CreateDirectory( $"{Root}/accounts" );
			long sequence = (previous == null ? 0 : previous.Sequence) + 1;
			destination = path + (sequence % 2 == 0 ? ".0" : ".1");
			FileSystem.Data.WriteAllText( destination, Json.Serialize( new UbSaveCopy { Sequence = sequence, Data = data, Checksum = Checksum( data ) } ) );
			var written = ReadCopy( destination );
			if ( written == null || written.Sequence != sequence ) throw new InvalidOperationException( "Écriture incomplète." );
			return true;
		}
		catch ( Exception e )
		{
			Log.Error( $"[Union Bank] Sauvegarde de {path} impossible : {e.Message}" );
			// L'appelant annule : cette copie douteuse ne doit pas pouvoir être relue.
			try { if ( destination != null && FileSystem.Data.FileExists( destination ) ) FileSystem.Data.DeleteFile( destination ); }
			catch ( Exception ) { }
			return false;
		}
	}
}
