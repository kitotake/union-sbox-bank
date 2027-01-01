using System;
using System.Threading.Tasks;
using Sandbox;

// Braquages, demandes de paiement et épargne : la mécanique, sans scène ni affichage. Exécuté par le serveur seul.

/// <summary>Suivi des intérêts d'un joueur connecté.</summary>
public class UbSaving
{
	public long Since;
	public long Lowest;
}

/// <summary>
/// Un braquage, de l'alarme au butin. La fermeture de l'endroit est enregistrée dès le départ :
/// redémarrer le serveur ou abandonner ne permet pas de recommencer.
/// </summary>
public class UbHeist
{
	readonly UbClock _clock = new UbClock();
	UbHeistRules _rules;
	string _place;
	public long Robber;

	public bool Running => _clock.Running;
	public int Percent( double now ) => _clock.Percent( now );
	public int Remaining( double now ) => _clock.Remaining( now, 0 );

	/// <summary>Motif de refus, ou null si le braquage commence.</summary>
	public string Start( UbBank bank, long steamId, UbHeistRules rules, string key, string place, double clock, long date )
	{
		if ( Running ) return "Braquage déjà en cours.";
		int closed = bank.Book.WaitLeft( key, date );
		if ( closed > 0 ) return $"Déjà braqué. Réessayez dans {UbBank.Duration( closed )}.";
		int wait = bank.Book.WaitLeft( rules.Group, date );
		if ( wait > 0 ) return $"Un braquage vient d'avoir lieu. Réessayez dans {UbBank.Duration( wait )}.";
		var refusal = bank.RobberyRefusal( steamId, rules );
		if ( refusal != null ) return refusal;
		if ( !bank.Book.Hold( key, date + rules.Seconds + rules.Down, rules.Group, date + rules.Seconds + rules.Wait, date ) ) return "Braquage impossible pour le moment.";
		if ( !_clock.TryStart( clock, rules.Seconds, 0 ) ) return "Braquage impossible pour le moment.";
		_rules = rules;
		_place = place;
		Robber = steamId;
		return null;
	}

	/// <summary>null tant que rien ne change. Sinon le braquage est fini, et la réponse est pour le braqueur.</summary>
	public UbReply Tick( UbBank bank, bool near, double clock )
	{
		if ( !Running ) return null;
		bool lost = !near || !bank.Game.CanAct( Robber );
		if ( !lost && !_clock.Done( clock ) ) return null;
		// Arrêté avant de payer : une erreur ne peut pas payer deux fois.
		_clock.Stop( clock, 0 );
		return lost ? UbReply.No( "Braquage échoué." ) : bank.PayRobber( Robber, Random.Shared.Next( _rules.Minimum, _rules.Maximum + 1 ), _place );
	}
}

/// <summary>Demande de paiement affichée par un terminal. Le montant et le vendeur restent sur le serveur.</summary>
public class UbTill
{
	public long Seller;
	public int Amount;
	/// <summary>Change à chaque demande : un client ne peut pas payer une demande remplacée entre-temps.</summary>
	public int Number;
	double _until;
	bool _paying;

	public bool Waiting => Amount > 0;

	void Clear()
	{
		Seller = 0;
		Amount = 0;
	}

	public UbReply Ask( UbBank bank, long seller, int amount, double now )
	{
		if ( Waiting ) return UbReply.No( "Ce terminal attend déjà un paiement." );
		if ( amount <= 0 || amount > bank.Settings.MaxTransaction ) return UbReply.No( $"Montant invalide (maximum {UbText.Money( bank.Settings.MaxTransaction )})." );
		if ( !bank.Game.EconomyOpen() ) return UbReply.No( "L'économie est fermée pour le moment." );
		if ( bank.Account( seller ) == null ) return UbReply.No( "Compte illisible : prévenez un administrateur." );
		var full = bank.RoomRefusal( seller, amount );
		if ( full != null ) return UbReply.No( full );
		Seller = seller;
		Amount = amount;
		Number++;
		_until = now + bank.Settings.TerminalSeconds;
		return UbReply.Yes( "Demande affichée. Le client peut payer." );
	}

	public UbReply Cancel( long steamId )
	{
		if ( !Waiting || steamId != Seller ) return UbReply.No( "Rien à annuler." );
		if ( _paying ) return UbReply.No( "Paiement en cours." );
		Clear();
		return UbReply.Yes( "Demande annulée." );
	}

	/// <summary>number et amount : ce que le client avait sous les yeux.</summary>
	public async Task<UbReply> Pay( UbBank bank, long client, int number, int amount )
	{
		if ( !Waiting || number != Number || amount != Amount ) return UbReply.No( "Cette demande n'est plus valable." );
		if ( _paying ) return UbReply.No( "Paiement en cours." );
		_paying = true;
		var task = bank.Pay( client, Seller, Amount );
		bool finished = await UbTasks.Finish( task );
		_paying = false;
		var reply = UbBank.Doubt();
		if ( finished ) reply = await task;
		// Payé, ou peut-être payé : la demande disparaît. Refusé : le client peut réessayer.
		if ( reply.Ok || reply.Unsure ) Clear();
		return reply;
	}

	/// <summary>true si la demande vient d'expirer, ou si le vendeur est parti.</summary>
	public bool Expire( bool near, double now )
	{
		if ( !Waiting || _paying || (near && now < _until) ) return false;
		Clear();
		return true;
	}
}
