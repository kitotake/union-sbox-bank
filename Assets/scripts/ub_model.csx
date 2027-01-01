using System;
using System.Collections.Generic;
using Dxura.RP.Game;

// Données de Union Bank. Breen refuse record, struct, interface et namespace : de simples classes suffisent.

/// <summary>Réglages, modifiables sur le portail DXRP dans la configuration globale de l'addon.</summary>
public class UbSettings
{
	public const string AddonId = "6f0b6a52-3c1e-4d7b-9a44-51c2e8d07b31";

	public int MaxTransaction { get; set; } = 1000000;
	public int CardPrice { get; set; } = 0;
	public int IronPrice { get; set; } = 10000;
	public int GoldPrice { get; set; } = 50000;
	public int DiamondPrice { get; set; } = 200000;
	/// <summary>Dépôt maximum de chaque carte. Il remplace MaxTransaction pour les dépôts.</summary>
	public int NormalLimit { get; set; } = 100000;
	public int IronLimit { get; set; } = 150000;
	public int GoldLimit { get; set; } = 450000;
	public int DiamondLimit { get; set; } = 1500000;
	/// <summary>false : maximum par dépôt. true : un dépôt ne peut pas faire dépasser ce solde au compte.</summary>
	public bool LimitIsBalance { get; set; } = false;
	public bool ApplyGovernmentTax { get; set; } = true;
	public int HistorySize { get; set; } = 30;

	public bool LaunderingEnabled { get; set; } = true;
	public int LaunderFeePercent { get; set; } = 30;
	public int LaunderDelaySeconds { get; set; } = 300;
	public int LaunderMinimum { get; set; } = 100;
	public int LaunderMaximum { get; set; } = 50000;
	public int LaunderCapacity { get; set; } = 500000;
	public int LaunderCooldownSeconds { get; set; } = 600;
	/// <summary>Une opération de ce montant ou plus apparaît dans les alertes de la console.</summary>
	public int AlertAmount { get; set; } = 100000;

	public bool RobberyEnabled { get; set; } = true;
	public int PoliceMinimum { get; set; } = 2;
	public int RobberyDurationSeconds { get; set; } = 180;
	public float RobberyRadius { get; set; } = 250f;
	public int GlobalCooldownSeconds { get; set; } = 900;
	public int VaultCooldownSeconds { get; set; } = 1800;
	public int RewardMinimum { get; set; } = 5000;
	public int RewardMaximum { get; set; } = 15000;
	public bool AutoWanted { get; set; } = true;

	/// <summary>Braquage d'un distributeur : ensuite, il reste hors service AtmDownSeconds.</summary>
	public bool AtmRobberyEnabled { get; set; } = true;
	public int AtmPoliceMinimum { get; set; } = 1;
	public int AtmRobberySeconds { get; set; } = 60;
	public int AtmRewardMinimum { get; set; } = 1000;
	public int AtmRewardMaximum { get; set; } = 4000;
	public int AtmDownSeconds { get; set; } = 1200;
	/// <summary>Attente avant qu'un autre distributeur puisse être braqué.</summary>
	public int AtmWaitSeconds { get; set; } = 300;

	/// <summary>Une demande de paiement sur un terminal expire après ce délai.</summary>
	public int TerminalSeconds { get; set; } = 120;

	/// <summary>Intérêts versés aux joueurs connectés, en pourcentage du plus petit solde de la période.</summary>
	public bool InterestEnabled { get; set; } = true;
	public int InterestMinutes { get; set; } = 60;
	public int InterestMaximum { get; set; } = 5000;
	public double NormalInterest { get; set; } = 0;
	public double IronInterest { get; set; } = 0.2;
	public double GoldInterest { get; set; } = 0.5;
	public double DiamondInterest { get; set; } = 1;

	/// <summary>Réglages du portail, corrigés s'ils sont impossibles.</summary>
	public static UbSettings Read()
	{
		UbSettings settings = null;
		try { settings = Config.Current.Addon<UbSettings>( Guid.Parse( AddonId ) ); }
		catch ( Exception e ) { Log.Warning( $"[Union Bank] Réglages illisibles, valeurs par défaut : {e.Message}" ); }
		return (settings ?? new UbSettings()).Fix();
	}

	public UbSettings Fix()
	{
		MaxTransaction = Math.Clamp( MaxTransaction, 1, 100000000 );
		CardPrice = Math.Clamp( CardPrice, 0, MaxTransaction );
		IronPrice = Math.Clamp( IronPrice, 0, 100000000 );
		GoldPrice = Math.Clamp( GoldPrice, 0, 100000000 );
		DiamondPrice = Math.Clamp( DiamondPrice, 0, 100000000 );
		NormalLimit = Math.Clamp( NormalLimit, 1, 100000000 );
		IronLimit = Math.Clamp( IronLimit, 1, 100000000 );
		GoldLimit = Math.Clamp( GoldLimit, 1, 100000000 );
		DiamondLimit = Math.Clamp( DiamondLimit, 1, 100000000 );
		HistorySize = Math.Clamp( HistorySize, 1, 200 );
		// Un blanchiment ne doit jamais rendre plus qu'il ne prend.
		LaunderFeePercent = Math.Clamp( LaunderFeePercent, 0, 100 );
		LaunderDelaySeconds = Math.Clamp( LaunderDelaySeconds, 0, 604800 );
		LaunderMinimum = Math.Clamp( LaunderMinimum, 1, MaxTransaction );
		LaunderMaximum = Math.Clamp( LaunderMaximum, LaunderMinimum, MaxTransaction );
		LaunderCapacity = Math.Clamp( LaunderCapacity, 1, 100000000 );
		LaunderCooldownSeconds = Math.Clamp( LaunderCooldownSeconds, 0, 604800 );
		AlertAmount = Math.Max( AlertAmount, 1 );
		PoliceMinimum = Math.Clamp( PoliceMinimum, 0, 64 );
		RobberyDurationSeconds = Math.Clamp( RobberyDurationSeconds, 5, 3600 );
		RobberyRadius = float.IsNaN( RobberyRadius ) ? 250f : Math.Clamp( RobberyRadius, 80f, 2000f );
		GlobalCooldownSeconds = Math.Clamp( GlobalCooldownSeconds, 0, 86400 );
		VaultCooldownSeconds = Math.Clamp( VaultCooldownSeconds, 0, 86400 );
		RewardMinimum = Math.Clamp( RewardMinimum, 1, MaxTransaction );
		RewardMaximum = Math.Clamp( RewardMaximum, RewardMinimum, MaxTransaction );
		AtmPoliceMinimum = Math.Clamp( AtmPoliceMinimum, 0, 64 );
		AtmRobberySeconds = Math.Clamp( AtmRobberySeconds, 5, 3600 );
		AtmRewardMinimum = Math.Clamp( AtmRewardMinimum, 1, MaxTransaction );
		AtmRewardMaximum = Math.Clamp( AtmRewardMaximum, AtmRewardMinimum, MaxTransaction );
		AtmDownSeconds = Math.Clamp( AtmDownSeconds, 0, 86400 );
		AtmWaitSeconds = Math.Clamp( AtmWaitSeconds, 0, 86400 );
		TerminalSeconds = Math.Clamp( TerminalSeconds, 10, 3600 );
		InterestMinutes = Math.Clamp( InterestMinutes, 1, 10080 );
		InterestMaximum = Math.Clamp( InterestMaximum, 0, 100000000 );
		NormalInterest = Rate( NormalInterest );
		IronInterest = Rate( IronInterest );
		GoldInterest = Rate( GoldInterest );
		DiamondInterest = Rate( DiamondInterest );
		return this;
	}

	static double Rate( double value ) => double.IsNaN( value ) ? 0 : Math.Clamp( value, 0.0, 100.0 );
}

/// <summary>Règles d'un braquage : celles du coffre ou celles d'un distributeur.</summary>
public class UbHeistRules
{
	public bool Enabled;
	public int Police;
	public int Seconds;
	public int Minimum;
	public int Maximum;
	/// <summary>Fermeture de l'endroit braqué, puis attente avant d'en braquer un autre du même genre.</summary>
	public int Down;
	public int Wait;
	public float Radius;
	public string Group;

	public static UbHeistRules Vault( UbSettings s ) => new UbHeistRules
	{
		Enabled = s.RobberyEnabled, Police = s.PoliceMinimum, Seconds = s.RobberyDurationSeconds, Minimum = s.RewardMinimum, Maximum = s.RewardMaximum,
		Down = s.VaultCooldownSeconds, Wait = s.GlobalCooldownSeconds, Radius = s.RobberyRadius, Group = "coffres"
	};

	public static UbHeistRules Atm( UbSettings s ) => new UbHeistRules
	{
		Enabled = s.AtmRobberyEnabled, Police = s.AtmPoliceMinimum, Seconds = s.AtmRobberySeconds, Minimum = s.AtmRewardMinimum, Maximum = s.AtmRewardMaximum,
		Down = s.AtmDownSeconds, Wait = s.AtmWaitSeconds, Radius = s.RobberyRadius, Group = "distributeurs"
	};
}

/// <summary>Les quatre cartes : 0 Normale, 1 Iron, 2 Gold, 3 Diamant.</summary>
public static class UbCards
{
	public const int Count = 4;
	public static int Fix( int tier ) => Math.Clamp( tier, 0, Count - 1 );
	public static string Name( int tier ) => tier == 1 ? "Iron" : tier == 2 ? "Gold" : tier == 3 ? "Diamant" : "Normale";
	/// <summary>Classe de style de la carte dessinée.</summary>
	public static string Style( int tier ) => tier == 1 ? "iron" : tier == 2 ? "gold" : tier == 3 ? "diamond" : "normal";
	/// <summary>Modèle 3D de la carte.</summary>
	public static string Model( int tier ) => $"models/union_bank/union_card_{(tier == 1 ? "iron" : tier == 2 ? "gold" : tier == 3 ? "diamant" : "normale")}.vmdl";
	public static int Price( UbSettings settings, int tier ) => tier == 1 ? settings.IronPrice : tier == 2 ? settings.GoldPrice : tier == 3 ? settings.DiamondPrice : settings.CardPrice;
	public static int Limit( UbSettings settings, int tier ) => tier == 1 ? settings.IronLimit : tier == 2 ? settings.GoldLimit : tier == 3 ? settings.DiamondLimit : settings.NormalLimit;
	/// <summary>Intérêts en pourcentage, 0 s'ils sont désactivés.</summary>
	public static double Rate( UbSettings settings, int tier ) => !settings.InterestEnabled ? 0 : tier == 1 ? settings.IronInterest : tier == 2 ? settings.GoldInterest : tier == 3 ? settings.DiamondInterest : settings.NormalInterest;
}

public class UbEntry
{
	public string Id { get; set; }
	public long Date { get; set; }
	public string Kind { get; set; }
	public int Amount { get; set; }
	public string Other { get; set; }
	/// <summary>Auteur, rempli seulement dans les journaux de la console.</summary>
	public string Who { get; set; }
	/// <summary>pending, done, cancelled, refunded, A_VERIFIER, ou settled quand un administrateur a tranché.</summary>
	public string Status { get; set; } = "pending";
}

/// <summary>Ce que la banque sauvegarde pour un joueur. Le solde bancaire, lui, appartient à DXRP.</summary>
public class UbAccount
{
	public const int CurrentVersion = 1;
	public int Version { get; set; } = CurrentVersion;
	public long SteamId { get; set; }
	public bool HasCard { get; set; }
	/// <summary>Niveau de carte acheté. Il reste au compte si la carte est perdue.</summary>
	public int CardTier { get; set; }
	public int Dirty { get; set; }
	/// <summary>Blanchiment en cours : montant à rendre (0 si aucun) et date Unix.</summary>
	public int LaunderPayout { get; set; }
	public long LaunderReadyAt { get; set; }
	/// <summary>Blanchisseur qui doit rendre l'argent, et date avant laquelle aucun autre dépôt n'est accepté.</summary>
	public string LaunderAt { get; set; }
	public long LaunderNextAt { get; set; }
	/// <summary>Carte bloquée par un administrateur.</summary>
	public bool CardBlocked { get; set; }
	public List<UbEntry> History { get; set; } = new List<UbEntry>();
}

public class UbSaveCopy
{
	public long Sequence { get; set; }
	public string Data { get; set; }
	public ulong Checksum { get; set; }
}

/// <summary>Réponse à une demande.</summary>
public class UbReply
{
	public bool Ok { get; set; }
	public string Message { get; set; }
	/// <summary>Issue inconnue : ne pas proposer de recommencer.</summary>
	public bool Unsure { get; set; }
	public static UbReply Yes( string message ) => new UbReply { Ok = true, Message = message };
	public static UbReply No( string message ) => new UbReply { Ok = false, Message = message };
}

/// <summary>Ce que le serveur montre au seul joueur qui consulte le distributeur.</summary>
public class UbView
{
	public bool Ready { get; set; }
	public string Name { get; set; }
	/// <summary>4 chiffres affichés sur la carte.</summary>
	public string Digits { get; set; }
	public bool HasCard { get; set; }
	public bool Blocked { get; set; }
	/// <summary>Un conseiller est sur la carte : les cartes s'achètent chez lui, pas ici.</summary>
	public bool SellerNearby { get; set; }
	public int Tier { get; set; }
	public int DepositLimit { get; set; }
	public double Interest { get; set; }
	public int InterestMinutes { get; set; }
	public int CardPrice { get; set; }
	public long Bank { get; set; }
	public long Cash { get; set; }
	public int Dirty { get; set; }
	public string Message { get; set; }
	public bool Success { get; set; }
	public List<UbContact> Players { get; set; } = new List<UbContact>();
	public List<UbEntry> History { get; set; } = new List<UbEntry>();
}

public class UbContact
{
	/// <summary>Texte : un SteamID dépasse la précision d'un nombre JSON.</summary>
	public string Id { get; set; }
	public string Name { get; set; }
}

/// <summary>Rafale de 5 demandes, puis 2 par seconde.</summary>
public class UbLimiter
{
	double _tokens = 5;
	double _last;

	public bool TryTake( double now )
	{
		_tokens = Math.Min( 5.0, _tokens + Math.Max( 0.0, now - _last ) * 2.0 );
		_last = now;
		if ( _tokens < 1 ) return false;
		_tokens -= 1;
		return true;
	}
}

/// <summary>Chronomètre d'un coffre : 0 disponible, 1 braquage en cours, 2 en attente.</summary>
public class UbClock
{
	double _start;
	double _end;
	double _free;
	public bool Running;

	public int State( double now, double globalFree ) => Running ? 1 : now < Math.Max( _free, globalFree ) ? 2 : 0;

	public bool TryStart( double now, double duration, double globalFree )
	{
		if ( State( now, globalFree ) != 0 ) return false;
		Running = true;
		_start = now;
		_end = now + duration;
		return true;
	}

	public bool Done( double now ) => Running && now >= _end;
	public int Percent( double now ) => Running ? (int)Math.Clamp( (now - _start) * 100.0 / (_end - _start), 0.0, 100.0 ) : 0;
	public int Remaining( double now, double globalFree ) => (int)Math.Ceiling( Math.Max( 0.0, (Running ? _end : Math.Max( _free, globalFree )) - now ) );

	public void Stop( double now, double cooldown )
	{
		Running = false;
		_free = now + cooldown;
	}
}
