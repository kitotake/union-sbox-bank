using Sandbox;

namespace UnionBank;

/// <summary>
/// Services partagés de la banque. L'inventaire lie lui-même ses sauvegardes au SteamID
/// (InventoryComponent.EnsurePlayerCharacter) : la banque ne doit jamais le faire à sa place.
/// </summary>
public sealed class UnionBankSystem : GameObjectSystem<UnionBankSystem>
{
	BankSettings _settings;
	BankStorage _storage;
	BankService _bank;
	LaunderService _launder;

	public BankSettings Settings => _settings ??= BankStorage.LoadSettings();
	public BankStorage Storage => _storage ??= new BankStorage( () => Settings );
	public BankService Bank => _bank ??= new BankService( Storage, () => Settings );
	public LaunderService Launder => _launder ??= new LaunderService( Storage );
	public double GlobalRobberyCooldownUntil { get; set; }

	public UnionBankSystem( Scene scene ) : base( scene ) { }
}
