# Union s&box Economy

Initial scaffold for wallet, bank, and transaction services in Union-RP.

## Status

No balances, transfers, salaries, bank accounts, or persistence behavior are implemented yet. This repository is only a module boundary and manifest scaffold.

## Integration

- Add-on id: `union_economy`.
- Target gamemode: `unionrp`.
- Framework dependency: `union_framework` API `0.1.x`.
- Namespace: `UnionFramework.Economy`.
- The server owns balances and validates every financial operation.
- Financial changes must be traceable and protected against repeated requests.
- The jobs module supplies salary rules; the economy module applies payments.
