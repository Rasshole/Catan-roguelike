# Balance sim (headless, .NET 8)
Compiles Assets/_Project/Scripts/Core directly. `dotnet run -c Release --project tools/balance-sim -- <args>` (see Program.cs for args: seat count, map, fish, seeds). Writes a CSV; `python3 tools/balance-sim/analyse.py <csv>` summarises win rates per leader/trait/quest. Standard run: 10,000 games, 5 players Extended, Fishermen ON, 12 VP.
