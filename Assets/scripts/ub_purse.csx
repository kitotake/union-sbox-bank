using System.Threading.Tasks;

/// <summary>
/// Où sont l'argent liquide, l'argent sale et la carte. Cette version fonctionne sans inventaire :
/// liquide = portefeuille DXRP, argent sale et carte = fichier de la banque.
/// Avec l'inventaire, UbItemPurse (ub_link.csx) la remplace.
/// </summary>
public class UbPurse
{
	public UbGame Game;

	/// <summary>false : le rangement du joueur n'est pas chargé. La banque refuse, elle ne change jamais de mode en route.</summary>
	public virtual bool Ready( long steamId ) => true;

	public virtual long Cash( long steamId ) => Game.Wallet( steamId );
	public virtual bool CanReceiveCash( long steamId, int amount ) => true;
	public virtual Task<bool> TakeCash( long steamId, int amount, string reason ) => Game.Charge( steamId, amount, reason, false );
	public virtual Task<bool> GiveCash( long steamId, int amount, string reason ) => Game.Credit( steamId, amount, reason, false );

	public virtual bool HasCard( UbAccount account ) => account.HasCard;
	/// <summary>Modifie le compte en mémoire ; l'appelant enregistre, et rappelle avec false si l'écriture échoue.</summary>
	public virtual bool SetCard( UbAccount account, bool owned )
	{
		account.HasCard = owned;
		return true;
	}

	public virtual bool CanReceiveDirty( long steamId, int amount ) => true;
	/// <summary>Transforme en objets ce que la banque gardait. Rien à faire sans inventaire.</summary>
	public virtual void Convert( UbAccount account, UbStore store ) { }

	public virtual int Dirty( UbAccount account ) => account.Dirty;
	/// <summary>Ajoute ou retire de l'argent sale, ou ne change rien et renvoie false. Même règle d'enregistrement.</summary>
	public virtual bool ChangeDirty( UbAccount account, int delta )
	{
		long total = (long)account.Dirty + delta;
		if ( total < 0 || total > int.MaxValue ) return false;
		account.Dirty = (int)total;
		return true;
	}
}
