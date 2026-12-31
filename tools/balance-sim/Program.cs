using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using CatanRoguelike.Core.Data;
using CatanRoguelike.Core.Match;

internal sealed class SeatRow
{
    public int Seat;
    public string Civ, Trait, Quest;
    public bool QuestDone, Winner, Boot;
    public int Vp;
}

internal sealed class GameRow
{
    public int Id, Seats, Seed, Rounds, Turns, Commands, Winner = -1, FirstSeat = -1, BootSeat = -1;
    public bool Fish;
    public MapSize Map;
    public string EndReason = "win", Error = "";
    public double Ms;
    public ulong Hash;
    public int[] Spend = new int[8];
    public int FishForCard, PassBoot, Overflow;
    public List<SeatRow> Rows = new();
}

internal static class Program
{
    private static int Main(string[] args)
    {
        int games = 10000, seed0 = 1570000, turnCap = 400, timeoutMs = 60000, threads = Environment.ProcessorCount;
        string outPath = "/workspace/catan-sim/results-v160.csv";
        int[] seatCounts = { 4, 5 };
        bool replay = false;
        for (int i = 0; i + 1 < args.Length; i += 2)
        {
            switch (args[i])
            {
                case "--games": games = int.Parse(args[i + 1]); break;
                case "--seed": seed0 = int.Parse(args[i + 1]); break;
                case "--out": outPath = args[i + 1]; break;
                case "--threads": threads = int.Parse(args[i + 1]); break;
                case "--turn-cap": turnCap = int.Parse(args[i + 1]); break;
                case "--seats": seatCounts = args[i + 1].Split(',').Select(int.Parse).ToArray(); break;
                case "--replay": replay = args[i + 1] == "1"; break;
            }
        }

        var jobs = new List<(int id, int seats, bool fish, int seed)>();
        for (int g = 0; g < games; g++)
        {
            int seats = seatCounts[g % seatCounts.Length];
            bool fish = true;
            jobs.Add((g, seats, fish, seed0 + g));
        }

        var results = new ConcurrentBag<GameRow>();
        var sw = Stopwatch.StartNew();
        int done = 0;
        Parallel.ForEach(jobs, new ParallelOptions { MaxDegreeOfParallelism = threads }, job =>
        {
            results.Add(Play(job.id, job.seats, job.fish, job.seed, turnCap, timeoutMs));
            int d = Interlocked.Increment(ref done);
            if (d % 500 == 0) Console.Error.WriteLine($"{d}/{jobs.Count} {sw.Elapsed.TotalSeconds:F0}s");
        });

        // Wall-clock timeouts: replay alone with a generous budget (deterministic per seed).
        foreach (var slow in results.Where(r => r.EndReason == "timeout").ToList())
        {
            var again = Play(slow.Id, slow.Seats, slow.Fish, slow.Seed, turnCap, timeoutMs * 10);
            Console.Error.WriteLine($"retry game {slow.Id} seed {slow.Seed}: {again.EndReason}");
            results = new ConcurrentBag<GameRow>(results.Where(r => r.Id != slow.Id).Append(again));
        }

        var list = results.OrderBy(r => r.Id).ToList();

        int mismatches = 0, checkedN = 0;
        if (replay)
        {
            foreach (var g in list.Where((_, i) => i % 20 == 0))
            {
                var again = Play(g.Id, g.Seats, g.Fish, g.Seed, turnCap, timeoutMs * 10);
                checkedN++;
                if (again.Hash != g.Hash || again.Winner != g.Winner || again.Turns != g.Turns) { mismatches++; Console.WriteLine($"MISMATCH game {g.Id} seed {g.Seed}"); }
            }
        }

        var sb = new StringBuilder("game,seed,seats,fishermen,map,end_reason,winner,first_seat,rounds,turns,commands,boot_seat,spend2,spend3,spend4,spend5,spend7,fish_for_card,pass_boot,overflow,hash,seat,seat_winner,civ,trait,quest,quest_done,vp,boot_holder,error\n");
        var inv = CultureInfo.InvariantCulture;
        foreach (var g in list)
        foreach (var r in g.Rows)
            sb.Append(string.Join(",", g.Id, g.Seed, g.Seats, g.Fish ? 1 : 0, g.Map, g.EndReason, g.Winner, g.FirstSeat, g.Rounds, g.Turns, g.Commands, g.BootSeat,
                g.Spend[2], g.Spend[3], g.Spend[4], g.Spend[5], g.Spend[7], g.FishForCard, g.PassBoot, g.Overflow, g.Hash.ToString(inv),
                r.Seat, r.Winner ? 1 : 0, r.Civ, r.Trait, r.Quest, r.QuestDone ? 1 : 0, r.Vp, r.Boot ? 1 : 0, g.Error.Replace(',', ';'))).Append('\n');
        File.WriteAllText(outPath, sb.ToString());

        var byReason = list.GroupBy(g => g.EndReason).Select(x => x.Key + "=" + x.Count());
        Console.WriteLine($"{list.Count} games in {sw.Elapsed.TotalSeconds:F1}s; " + string.Join(" ", byReason) + $"; replay checked {checkedN}, mismatches {mismatches}");
        foreach (var g in list.Where(g => g.EndReason != "win").Take(20))
            Console.WriteLine($"  game {g.Id} seed {g.Seed} {g.Seats}p fish={g.Fish}: {g.EndReason} {g.Error}");
        return 0;
    }

    private static GameRow Play(int id, int seats, bool fish, int seed, int turnCap, int timeoutMs)
    {
        var g = new GameRow { Id = id, Seats = seats, Fish = fish, Seed = seed };
        var sw = Stopwatch.StartNew();
        MatchController match = null;
        try
        {
            var map = MatchConfig.RecommendedMap(seats);
            g.Map = map;
            var config = MatchConfig.Create(seats, 0, seed, map, partyRules: true);
            config.Fishermen = fish;
            match = new MatchController(config);
            var s = match.State;
            while (!match.IsOver)
            {
                if (s.TurnNumber >= turnCap) { g.EndReason = "turn_cap"; break; }
                if (sw.ElapsedMilliseconds > timeoutMs) { g.EndReason = "timeout"; break; }
                if (g.Commands > 300000) { g.EndReason = "command_cap"; break; }
                var command = MatchRunner.PendingAiResponse(match) ?? MatchAi.ChooseCommand(match);
                if (command == null) { g.EndReason = "no_command"; g.Error = s.Phase.ToString(); break; }
                var result = match.Apply(command);
                g.Commands++;
                if (!result.Ok) { g.EndReason = "invalid_command"; g.Error = $"{command}: {result.Error}"; break; }
                switch (command.Type)
                {
                    case MatchCommandType.SpendFish:
                        if (command.Pick >= 0 && command.Pick < 8) g.Spend[command.Pick]++;
                        break;
                    case MatchCommandType.FishForCard: g.FishForCard++; break;
                    case MatchCommandType.PassOldBoot: g.PassBoot++; break;
                    case MatchCommandType.ResolveFishOverflow: g.Overflow++; break;
                }
                if (g.FirstSeat < 0 && s.Phase == MatchPhase.Roll)
                    g.FirstSeat = s.CurrentSeat;
            }
        }
        catch (Exception ex)
        {
            g.EndReason = "exception";
            g.Error = (ex.GetType().Name + ": " + ex.Message).Replace('\n', ' ');
        }
        g.Ms = sw.Elapsed.TotalMilliseconds;
        if (match != null)
        {
            var s = match.State;
            g.Rounds = s.Round;
            g.Turns = s.TurnNumber;
            g.Winner = s.Winner ?? -1;
            g.BootSeat = fish ? s.OldBootSeat : -1;
            g.Hash = s.ComputeHash();
            if (g.EndReason == "win" && g.Winner < 0) g.EndReason = "no_winner";
            foreach (var seat in s.Seats)
                g.Rows.Add(new SeatRow
                {
                    Seat = seat.Index, Civ = seat.Civilization.ToString(), Trait = seat.Trait.ToString(), Quest = seat.Quest.ToString(),
                    QuestDone = seat.QuestDone, Winner = s.Winner == seat.Index, Vp = seat.VictoryPoints,
                    Boot = fish && s.OldBootSeat == seat.Index
                });
        }
        return g;
    }
}
