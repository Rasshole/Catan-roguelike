using System.Collections.Generic;
using System.Linq;
using CatanRoguelike.Core;
using CatanRoguelike.Core.Hex;
using CatanRoguelike.Core.Map;
using CatanRoguelike.Core.Shop;
using CatanRoguelike.Core.Yield;

namespace CatanRoguelike.Core.Data
{
    public static class MapPresets
    {
        /// <summary>7-hex flower — tutorial / fast runs.</summary>
        public static IReadOnlyList<(HexCoord coord, ResourceType resource)> SmallSevenHex()
        {
            return new List<(HexCoord, ResourceType)>
            {
                (new HexCoord(0, 0), ResourceType.Wood),
                (new HexCoord(1, 0), ResourceType.Brick),
                (new HexCoord(1, -1), ResourceType.Wheat),
                (new HexCoord(0, -1), ResourceType.Sheep),
                (new HexCoord(-1, 0), ResourceType.Stone),
                (new HexCoord(-1, 1), ResourceType.Wood),
                (new HexCoord(0, 1), ResourceType.Wheat),
            };
        }

        /// <summary>
        /// 13-hex board — center + ring 1 (6) + 6 alternating tiles from ring 2.
        /// Classic mid-size shape (not the full 19-hex Catan ring).
        /// </summary>
        public static IReadOnlyList<(HexCoord coord, ResourceType resource)> MediumThirteenHex()
        {
            var resources = new[]
            {
                ResourceType.Wood, ResourceType.Brick, ResourceType.Wheat,
                ResourceType.Sheep, ResourceType.Stone,
                ResourceType.Wood, ResourceType.Brick, ResourceType.Wheat,
                ResourceType.Sheep, ResourceType.Stone,
                ResourceType.Wheat, ResourceType.Sheep, ResourceType.Stone
            };

            return BuildFromCoords(ThirteenHexCoords(), resources);
        }

        /// <summary>
        /// 19-hex classic Catan shape (radius 2 ring + center).
        /// Resource counts: 4 wood, 4 wheat, 4 sheep, 3 brick, 3 ore, 1 desert (center).
        /// </summary>
        public static IReadOnlyList<(HexCoord coord, ResourceType resource)> LargeNineteenHex()
        {
            var resources = new[]
            {
                ResourceType.Stone, // center — marked desert in CreateBoard / ApplyDesertCenter
                ResourceType.Wood, ResourceType.Wheat, ResourceType.Sheep,
                ResourceType.Brick, ResourceType.Wood, ResourceType.Wheat,
                ResourceType.Sheep, ResourceType.Stone, ResourceType.Wood,
                ResourceType.Wheat, ResourceType.Sheep, ResourceType.Brick,
                ResourceType.Wood, ResourceType.Wheat, ResourceType.Sheep,
                ResourceType.Stone, ResourceType.Brick, ResourceType.Stone
            };

            return BuildFromSpiral(2, resources);
        }

        /// <summary>
        /// Classic 5–6 player island (30 land hexes) — row widths 3,4,5,6,5,4,3. v135: every row is centred on the
        /// same axis (world x = −½ hex, through the middle of the 6-wide row), so the island mirrors left/right and
        /// top/bottom instead of leaning like a parallelogram. The desert (0,0) is one of the two middle hexes.
        /// </summary>
        private static readonly int[] ExtendedThirtyHexRowR = { -3, -2, -1, 0, 1, 2, 3 };

        private static readonly int[][] ExtendedThirtyHexRowQ =
        {
            new[] { 0, 1, 2 },
            new[] { -1, 0, 1, 2 },
            new[] { -2, -1, 0, 1, 2 },
            new[] { -3, -2, -1, 0, 1, 2 },
            new[] { -3, -2, -1, 0, 1 },
            new[] { -3, -2, -1, 0 },
            new[] { -3, -2, -1 }
        };

        public static IEnumerable<HexCoord> ExtendedThirtyHexCoords()
        {
            for (int row = 0; row < ExtendedThirtyHexRowR.Length; row++)
            {
                int r = ExtendedThirtyHexRowR[row];
                foreach (int q in ExtendedThirtyHexRowQ[row])
                    yield return new HexCoord(q, r);
            }
        }

        /// <summary>37-hex full radius-3 hexagon.</summary>
        public static IEnumerable<HexCoord> HugeThirtySevenHexCoords() =>
            HexMath.Spiral(new HexCoord(0, 0), 3);

        /// <summary>
        /// v137: the ratio multiset is spread over the island per seed (it used to be laid out in coordinate order,
        /// which grouped every terrain into one band). The same seed always gives the same island.
        /// </summary>
        public static IReadOnlyList<(HexCoord coord, ResourceType resource)> ExtendedThirtyHex(int? seed = null)
        {
            var coords = ExtendedThirtyHexCoords().ToList();
            return ShuffleTerrain(BuildFromCoords(coords, BuildResourcesForLandCoords(coords, new HexCoord(0, 0))),
                new HexCoord(0, 0), seed ?? 0);
        }

        /// <summary>v145 Seafarers "Islands": desert of the home island (robber start).</summary>
        public static readonly HexCoord IslandsDesert = new(-1, 1);

        /// <summary>v145: true for maps with playable sea (ships, the pirate).</summary>
        public static bool IsSeafarers(MapSize size) => size == MapSize.Islands;

        /// <summary>v145 home island: the west half of the radius-3 hexagon (22 hexes, q ≤ 0).</summary>
        public static IEnumerable<HexCoord> IslandsHomeCoords() =>
            HexMath.Spiral(new HexCoord(0, 0), 3).Where(h => h.Q <= 0);

        /// <summary>v145: the two islets east of the strait (q = 1 is open sea): 4 hexes north, 3 south.</summary>
        public static readonly HexCoord[] IslandsIsletCoords =
        {
            new(2, -3), new(3, -3), new(2, -2), new(3, -2),
            new(2, 0), new(3, 0), new(2, 1)
        };

        public static IEnumerable<HexCoord> IslandsLandCoords() => IslandsHomeCoords().Concat(IslandsIsletCoords);

        /// <summary>v145: playable sea — every hex within radius 4 that isn't land (the strait, the gap and the frame ring).</summary>
        public static IEnumerable<HexCoord> IslandsSeaCoords()
        {
            var land = new HashSet<HexCoord>(IslandsLandCoords());
            return HexMath.Spiral(new HexCoord(0, 0), 4).Where(h => !land.Contains(h));
        }

        public static IReadOnlyList<(HexCoord coord, ResourceType resource)> IslandsTwentyNineHex(int? seed = null)
        {
            var coords = IslandsLandCoords().ToList();
            return ShuffleTerrain(BuildFromCoords(coords, BuildResourcesForLandCoords(coords, IslandsDesert)),
                IslandsDesert, seed ?? 0);
        }

        public static IReadOnlyList<(HexCoord coord, ResourceType resource)> HugeThirtySevenHex(int? seed = null)
        {
            var coords = HugeThirtySevenHexCoords().ToList();
            return ShuffleTerrain(BuildFromCoords(coords, BuildResourcesForLandCoords(coords, new HexCoord(0, 0))),
                new HexCoord(0, 0), seed ?? 0);
        }

        /// <summary>Largest same-terrain group allowed by <see cref="ShuffleTerrain"/>.</summary>
        public const int MaxTerrainClusterSize = 2;

        /// <summary>
        /// Seeded shuffle of the productive terrain (the <paramref name="fixedCoord"/> placeholder, the desert,
        /// stays put), then swaps that break up same-terrain neighbours until no group is larger than
        /// <see cref="MaxTerrainClusterSize"/> and only a few same-terrain edges remain, like a well-shuffled table.
        /// </summary>
        public static List<(HexCoord coord, ResourceType resource)> ShuffleTerrain(
            IReadOnlyList<(HexCoord coord, ResourceType resource)> preset, HexCoord fixedCoord, int seed)
        {
            var coords = preset.Where(p => !p.coord.Equals(fixedCoord)).Select(p => p.coord).ToList();
            var types = preset.Where(p => !p.coord.Equals(fixedCoord)).Select(p => p.resource).ToArray();
            var rng = new System.Random(unchecked(seed * 31 + 0x7E11A1));
            for (int i = types.Length - 1; i > 0; i--)
            {
                int j = rng.Next(i + 1);
                (types[i], types[j]) = (types[j], types[i]);
            }

            var index = new Dictionary<HexCoord, int>();
            for (int i = 0; i < coords.Count; i++)
                index[coords[i]] = i;
            var neighbours = coords.Select(c => HexCoord.Directions.Select(d => c + d)
                .Where(index.ContainsKey).Select(n => index[n]).ToArray()).ToArray();
            int edges = neighbours.Sum(n => n.Length) / 2;
            int targetPairs = System.Math.Max(1, edges / 16);

            int Score() => SameTerrainPairs(types, neighbours) * 4
                           + System.Math.Max(0, LargestCluster(types, neighbours) - MaxTerrainClusterSize) * 10;

            int score = Score();
            for (int step = 0; step < 4000; step++)
            {
                if (SameTerrainPairs(types, neighbours) <= targetPairs
                    && LargestCluster(types, neighbours) <= MaxTerrainClusterSize)
                    break;
                int a = rng.Next(types.Length), b = rng.Next(types.Length);
                if (types[a] == types[b])
                    continue;
                (types[a], types[b]) = (types[b], types[a]);
                int next = Score();
                if (next <= score)
                    score = next;
                else
                    (types[a], types[b]) = (types[b], types[a]);
            }

            var byCoord = new Dictionary<HexCoord, ResourceType>();
            for (int i = 0; i < coords.Count; i++)
                byCoord[coords[i]] = types[i];
            return preset.Select(p => (p.coord, byCoord.TryGetValue(p.coord, out var t) ? t : p.resource)).ToList();
        }

        private static int SameTerrainPairs(ResourceType[] types, int[][] neighbours)
        {
            int pairs = 0;
            for (int i = 0; i < types.Length; i++)
                foreach (int n in neighbours[i])
                    if (n > i && types[n] == types[i])
                        pairs++;
            return pairs;
        }

        private static int LargestCluster(ResourceType[] types, int[][] neighbours)
        {
            var seen = new bool[types.Length];
            int best = 0;
            var stack = new Stack<int>();
            for (int i = 0; i < types.Length; i++)
            {
                if (seen[i])
                    continue;
                int size = 0;
                seen[i] = true;
                stack.Push(i);
                while (stack.Count > 0)
                {
                    int c = stack.Pop();
                    size++;
                    foreach (int n in neighbours[c])
                        if (!seen[n] && types[n] == types[i])
                        {
                            seen[n] = true;
                            stack.Push(n);
                        }
                }

                best = System.Math.Max(best, size);
            }

            return best;
        }

        private static ResourceType[] BuildResourcesForLandCoords(
            IReadOnlyList<HexCoord> coords, HexCoord desertCoord)
        {
            int productive = coords.Count - 1;
            var multiset = BuildProductiveResourceMultiset(productive);
            var resources = new ResourceType[coords.Count];
            int pi = 0;
            for (int i = 0; i < coords.Count; i++)
            {
                if (coords[i].Equals(desertCoord))
                    resources[i] = ResourceType.Stone;
                else
                    resources[i] = multiset[pi++];
            }

            return resources;
        }

        /// <summary>Classic ratios for productive land hexes (excludes desert).</summary>
        private static ResourceType[] BuildProductiveResourceMultiset(int productiveCount)
        {
            int wood = RoundRatio(productiveCount, 4, 18);
            int sheep = RoundRatio(productiveCount, 4, 18);
            int wheat = RoundRatio(productiveCount, 4, 18);
            int brick = RoundRatio(productiveCount, 3, 18);
            int stone = productiveCount - wood - sheep - wheat - brick;
            if (stone < 0)
                stone = 0;

            var list = new List<ResourceType>(productiveCount);
            AddMany(list, ResourceType.Wood, wood);
            AddMany(list, ResourceType.Sheep, sheep);
            AddMany(list, ResourceType.Wheat, wheat);
            AddMany(list, ResourceType.Brick, brick);
            AddMany(list, ResourceType.Stone, stone);

            while (list.Count < productiveCount)
                list.Add(ResourceType.Wheat);
            while (list.Count > productiveCount)
                list.RemoveAt(list.Count - 1);

            return list.ToArray();
        }

        private static int RoundRatio(int total, int part, int whole) =>
            (int)System.Math.Round(total * (double)part / whole);

        private static void AddMany(List<ResourceType> list, ResourceType type, int count)
        {
            for (int i = 0; i < count; i++)
                list.Add(type);
        }

        /// <summary>
        /// 13 tiles: classic compact Catan — full 19-hex radius-2 board minus the 6 outer corner tiles.
        /// Outer edge keeps flat sides (4 board neighbors); corners (3 board neighbors) are removed.
        /// </summary>
        public static IEnumerable<HexCoord> ThirteenHexCoords()
        {
            var center = new HexCoord(0, 0);
            var full = HexMath.Spiral(center, 2).ToList();
            var set = full.ToHashSet();

            foreach (var coord in full)
            {
                if (HexMath.Distance(center, coord) < 2)
                {
                    yield return coord;
                    continue;
                }

                int neighbors = 0;
                foreach (var dir in HexCoord.Directions)
                {
                    if (set.Contains(coord + dir))
                        neighbors++;
                }

                if (neighbors > 3)
                    yield return coord;
            }
        }

        public static string GetDisplayName(MapSize size) => size switch
        {
            MapSize.Small => "Tutorial — 7 hex",
            MapSize.Medium => "Compact — 13 hex",
            MapSize.Large => "Base — 19 hex (3–4 players)",
            MapSize.Extended => "Extended — 30 hex (5–6 players)",
            MapSize.Huge => "Huge — 37 hex (7–8+ players)",
            MapSize.Islands => "Islands — 29 hex, ships (3–4 players)",
            _ => size.ToString()
        };

        public static string GetDescription(MapSize size) => size switch
        {
            MapSize.Small => "Quick tutorial — a small flower of seven hexes.",
            MapSize.Medium => "The 19-hex shape without its six corners — flat edges, a mini Catan.",
            MapSize.Large => "Standard Catan: 18 tokens, 9 ports, desert center.",
            MapSize.Extended => "Colonist extended table — 30 land hexes.",
            MapSize.Huge => "Full radius-3 island — largest standard hexagon.",
            MapSize.Islands => "Seafarers: start on the home island, sail ships to two islets; the pirate rules the sea.",
            _ => ""
        };

        private static List<(HexCoord coord, ResourceType resource)> BuildFromSpiral(
            int radius, ResourceType[] resources)
        {
            var coords = HexMath.Spiral(new HexCoord(0, 0), radius).ToList();
            return BuildFromCoords(coords, resources);
        }

        private static List<(HexCoord coord, ResourceType resource)> BuildFromCoords(
            IEnumerable<HexCoord> coords, ResourceType[] resources)
        {
            var result = new List<(HexCoord, ResourceType)>();
            int i = 0;
            foreach (var coord in coords)
            {
                if (i >= resources.Length)
                    throw new System.InvalidOperationException(
                        $"Map preset mismatch: {i + 1} coords but only {resources.Length} resources.");
                result.Add((coord, resources[i++]));
            }

            if (i != resources.Length)
                throw new System.InvalidOperationException(
                    $"Map preset mismatch: {resources.Length} resources but only {i} coords.");

            return result;
        }

        /// <summary>
        /// Adds missing hexes from the target preset onto a live board.
        /// Existing buildings, roads, and robber position are preserved.
        /// </summary>
        public static int ExpandBoard(BoardState board, MapSize targetSize, int? seed = null)
        {
            var preset = GetLandPreset(targetSize, seed);

            int added = 0;
            foreach (var (coord, resource) in preset)
            {
                if (board.Tiles.ContainsKey(coord))
                    continue;

                board.Tiles[coord] = CreateLandTile(coord, resource);
                added++;
            }

            if (added == 0)
                return 0;

            var allCoords = new HashSet<HexCoord>(board.Tiles.Keys);
            foreach (var coord in allCoords)
                board.Tiles[coord].IsCoastal = IsCoastalTile(coord, allCoords);

            ApplyDesertCenter(board, targetSize);

            NumberTokenLibrary.AssignMissingTokens(board, seed);

            var ports = PortAccess.DiscoverPorts(board);
            SeaFrameSlotLayout.AssignPortSeaSlots(board, ports);

            return added;
        }

        public static BoardState CreateBoard(
            MapSize size = MapSize.Small,
            int? seed = null,
            MapGenerationOptions options = default)
        {
            var preset = GetLandPreset(size, seed);
            // v146: pass & play shuffles every hand-laid map per match seed (Small/Medium have no desert to keep).
            if (options.ShuffleTerrain && size == MapSize.Large)
                preset = ShuffleTerrain(preset, new HexCoord(0, 0), seed ?? 0);
            else if (options.ShuffleTerrain && (size == MapSize.Small || size == MapSize.Medium))
                preset = ShuffleTerrain(preset, new HexCoord(int.MinValue / 2, 0), seed ?? 0);

            var board = new BoardState();
            var coords = new HashSet<HexCoord>();

            foreach (var (coord, resource) in preset)
            {
                coords.Add(coord);
                board.Tiles[coord] = CreateLandTile(coord, resource);
            }

            foreach (var coord in coords)
            {
                board.Tiles[coord].IsCoastal = IsCoastalTile(coord, coords);
            }

            // Small: robber on outer wheat — center wood is too punishing for hybrid production.
            var robberStart = size == MapSize.Small
                ? new HexCoord(1, -1)
                : size == MapSize.Islands ? IslandsDesert : new HexCoord(0, 0);
            board.PlaceRobber(robberStart);

            ApplyDesertCenter(board, size);
            if (size == MapSize.Islands)
            {
                var desert = board.Tiles[IslandsDesert];
                desert.IsDesert = true;
                desert.NumberToken = null;
                foreach (var sea in IslandsSeaCoords())
                    board.SeaHexes.Add(sea);
                foreach (var home in IslandsHomeCoords())
                    board.SetupLandHexes.Add(home);
            }

            NumberTokenLibrary.AssignMissingTokens(board, seed);

            // v146: pass & play also shuffles which harbour type sits where (positions stay on the fixed frame).
            if (options.ShuffleTerrain)
                board.PortShuffleSeed = seed ?? 0;
            var ports = PortAccess.DiscoverPorts(board);
            SeaFrameSlotLayout.AssignPortSeaSlots(board, ports);
            if (options.FishermenOfCatan)
            {
                SeaFrameSlotLayout.AssignFishSeaGrounds(board, seed);
                if (!options.GoldenDesert)
                    ApplyDesertFishingLake(board);
                // T&B: the robber starts next to the board, not on the lake (or a fishing ground).
                board.ClearRobber();
            }

            return board;
        }

        private static IReadOnlyList<(HexCoord coord, ResourceType resource)> GetLandPreset(MapSize size, int? seed) =>
            size switch
            {
                MapSize.Medium => MediumThirteenHex(),
                MapSize.Large => LargeNineteenHex(),
                MapSize.Extended => ExtendedThirtyHex(seed),
                MapSize.Huge => HugeThirtySevenHex(seed),
                MapSize.Islands => IslandsTwentyNineHex(seed),
                _ => SmallSevenHex()
            };

        private static void ApplyDesertCenter(BoardState board, MapSize size)
        {
            if (size != MapSize.Large && size != MapSize.Extended && size != MapSize.Huge)
                return;

            if (!board.TryGetTile(new HexCoord(0, 0), out var center))
                return;

            center.IsDesert = true;
            center.NumberToken = null;
        }

        private static void ApplyDesertFishingLake(BoardState board)
        {
            // v146: the lake replaces the desert wherever it is (centre on the classic maps, the Islands desert).
            var center = new HexCoord(0, 0);
            if (!board.TryGetTile(center, out var tile) || !tile.IsDesert)
            {
                tile = board.Tiles.Values.Where(t => t.IsDesert).OrderBy(t => t.Coord.Q).ThenBy(t => t.Coord.R)
                    .FirstOrDefault();
                if (tile == null)
                    return;
            }

            tile.IsFishTile = true;
            tile.FishValue = 0;
            tile.IsCoastal = true;
            board.LakeHex = tile.Coord;
        }

        /// <summary>Coastal = has at least one missing neighbor (board edge → port vertex).</summary>
        public static bool IsCoastalTile(HexCoord coord, HashSet<HexCoord> allTiles)
        {
            foreach (var dir in HexCoord.Directions)
            {
                if (!allTiles.Contains(coord + dir))
                    return true;
            }
            return false;
        }

        public static int GetHexCount(MapSize size) => (int)size;

        private static HexTileData CreateLandTile(HexCoord coord, ResourceType resource)
        {
            var tile = new HexTileData(coord, resource, isCoastal: false);
            return tile;
        }
    }
}
