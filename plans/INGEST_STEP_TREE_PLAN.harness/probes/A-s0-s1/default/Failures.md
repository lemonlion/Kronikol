# No failures

All 20 scenarios passed. Kronikol 5.31.2+5599924189521cab8a2d229af944928405d25e1c.

This file is written on every run, so its absence means the run did not finish — not that
nothing broke. To look around anyway, without opening the report:

```bash
kronikol query summary .
kronikol query services .
```

No `kronikol` here? `dotnet run --file query.cs -- summary .` in this directory takes the same arguments, with nothing to install and no network.
