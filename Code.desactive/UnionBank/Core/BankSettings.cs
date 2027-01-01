using System;

namespace UnionBank;

/// <summary>Réglages lus sur l'hôte dans data/union-bank/config.json. Aucune recompilation nécessaire.</summary>
public sealed class BankSettings
{
	public int MaxTransaction { get; set; } = 1_000_000;
	/// <summary>Délai minimum entre deux demandes d'un même joueur.</summary>
	public float OperationCooldownSeconds { get; set; } = 1f;
	/// <summary>Applique au dépôt la taxe du gouvernement DXRP, comme le distributeur DXRP.</summary>
	public bool ApplyGovernmentTax { get; set; } = true;
	public int CardPrice { get; set; } = 0;
	public int HistorySize { get; set; } = 30;

	public bool LaunderingEnabled { get; set; } = true;
	public int LaunderFeePercent { get; set; } = 30;
	public int LaunderDelaySeconds { get; set; } = 300;
	public int LaunderMinimum { get; set; } = 100;
	public int LaunderMaximum { get; set; } = 50_000;

	public bool RobberyEnabled { get; set; } = true;
	public int PoliceMinimum { get; set; } = 2;
	public int RobberyDurationSeconds { get; set; } = 180;
	public float RobberyRadius { get; set; } = 250f;
	/// <summary>Attente commune à tous les coffres.</summary>
	public int GlobalCooldownSeconds { get; set; } = 900;
	/// <summary>Attente propre au coffre braqué.</summary>
	public int VaultCooldownSeconds { get; set; } = 1800;
	public int RewardMinimum { get; set; } = 5_000;
	public int RewardMaximum { get; set; } = 15_000;
	public bool RewardDirtyMoney { get; set; } = true;
	public bool AutoWanted { get; set; } = true;

	/// <summary>Corrige les valeurs impossibles d'un fichier modifié à la main.</summary>
	public BankSettings Normalize()
	{
		MaxTransaction = Math.Clamp( MaxTransaction, 1, 100_000_000 );
		OperationCooldownSeconds = float.IsFinite( OperationCooldownSeconds ) ? Math.Clamp( OperationCooldownSeconds, 0.25f, 30f ) : 1f;
		CardPrice = Math.Clamp( CardPrice, 0, MaxTransaction );
		HistorySize = Math.Clamp( HistorySize, 1, 200 );
		// Un blanchiment ne doit jamais rendre plus qu'il ne prend.
		LaunderFeePercent = Math.Clamp( LaunderFeePercent, 0, 100 );
		LaunderDelaySeconds = Math.Clamp( LaunderDelaySeconds, 0, 7 * 24 * 3600 );
		LaunderMinimum = Math.Clamp( LaunderMinimum, 1, MaxTransaction );
		LaunderMaximum = Math.Clamp( LaunderMaximum, LaunderMinimum, MaxTransaction );
		PoliceMinimum = Math.Clamp( PoliceMinimum, 0, 64 );
		RobberyDurationSeconds = Math.Clamp( RobberyDurationSeconds, 5, 3600 );
		RobberyRadius = float.IsFinite( RobberyRadius ) ? Math.Clamp( RobberyRadius, 80f, 2000f ) : 250f;
		GlobalCooldownSeconds = Math.Clamp( GlobalCooldownSeconds, 0, 24 * 3600 );
		VaultCooldownSeconds = Math.Clamp( VaultCooldownSeconds, 0, 24 * 3600 );
		RewardMinimum = Math.Clamp( RewardMinimum, 1, MaxTransaction );
		RewardMaximum = Math.Clamp( RewardMaximum, RewardMinimum, MaxTransaction );
		return this;
	}
}
