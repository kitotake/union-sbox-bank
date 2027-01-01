namespace UnionBank;

public sealed record AtmPlayer( string Name, long SteamId );
public sealed record AtmLine( string Kind, int Amount, string Status, long Date );

/// <summary>Ce que l'hôte envoie au seul joueur qui consulte le distributeur.</summary>
public sealed record AtmData( bool HasCard, bool Ready, int Cash, int Dirty, long Bank, int CardPrice,
	string Message, bool Success, AtmPlayer[] Players, AtmLine[] History );
