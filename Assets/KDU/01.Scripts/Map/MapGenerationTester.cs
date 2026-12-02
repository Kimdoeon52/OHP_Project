using System.Collections;
using System.Collections.Generic;
using System.Text;
using UnityEngine;
using UnityEngine.Tilemaps;

/// <summary>
/// 맵 생성 실험용
/// </summary>
public class MapGenerationTester : MonoBehaviour
{
    [Header("의존성")]
    [SerializeField] private MapGenerator generator;
    [SerializeField] private LoopBuilder builder;
    [SerializeField] private DefaultPainter painter;

    [Header("입력")]
    [SerializeField] private int runSeed = 12345;
    [SerializeField] private int depth = 1;
    [SerializeField] private int stressTestCount = 100;

    [ContextMenu("1) 단일 생성")]
    public void GenerateOnce()
    {
        if (!ValidateRefs())
            return;

        var rooms = generator.Generate(runSeed, depth, builder, painter);
        Report(rooms);
    }

    [ContextMenu("2) 결정론 테스트")]
    public void DeterminismTest()
    {
        if (!ValidateRefs())
            return;

        // 플레이 모드는 Destroy 지연 때문에 프레임 대기 필요
        if (Application.isPlaying)
        {
            StartCoroutine(DeterminismRoutine());
        }
        else
        {
            var it = DeterminismRoutine();
            while (it.MoveNext())
            {
            }
        }
    }

    // A → 다른 시드 → A 순으로 생성해 층 간 상태 누수까지 검사
    private IEnumerator DeterminismRoutine()
    {
        var roomsA = generator.Generate(runSeed, depth, builder, painter);
        yield return null;
        var first = SnapshotFloor(roomsA);

        generator.Generate(unchecked(runSeed + 1), depth, builder, painter);
        yield return null;

        var roomsB = generator.Generate(runSeed, depth, builder, painter);
        yield return null;
        var second = SnapshotFloor(roomsB);

        int diff = FirstDiff(first, second);
        if (diff < 0)
        {
            Debug.Log($"[Determinism seed={runSeed} depth={depth}] PASS  항목 {first.Count}개 일치");
            yield break;
        }

        string a = diff < first.Count ? first[diff] : "<없음>";
        string b = diff < second.Count ? second[diff] : "<없음>";
        Debug.LogError($"[Determinism seed={runSeed} depth={depth}] FAIL  항목 {first.Count} vs {second.Count}\n  1차: {a}\n  2차: {b}");
    }

    // 방·타일·스폰 오브젝트 스냅샷 (정렬됨)
    private List<string> SnapshotFloor(List<RoomData> rooms)
    {
        var lines = new List<string>();
        if (rooms != null)
        {
            foreach (var r in rooms)
                lines.Add($"room {r.type} {r.bounds} cells={r.floorCells?.Count ?? 0} dist={r.distanceFromSafe} sp={r.specialKind} se={r.secretKind}");
        }

        var tm = generator.Tilemaps;
        if (tm != null)
        {
            AddTiles(lines, "floor", tm.floor);
            AddTiles(lines, "wall", tm.wall);
            AddTiles(lines, "hazard", tm.hazard);
        }

        AddObjects<EnemyBase>(lines, e => e.Data != null ? e.Data.name : "");
        AddObjects<ItemPickup>(lines, p => p.item != null && p.item.data != null ? p.item.data.name : "");
        AddObjects<GoldPickup>(lines, null);
        AddObjects<GridChest>(lines, null);
        AddObjects<KeyPickup>(lines, null);
        AddObjects<GridDoor>(lines, d => d.Kind.ToString());
        AddObjects<GridExit>(lines, null);

        lines.Sort(System.StringComparer.Ordinal);
        return lines;
    }

    private static void AddTiles(List<string> lines, string label, Tilemap map)
    {
        if (map == null)
            return;

        foreach (var pos in map.cellBounds.allPositionsWithin)
        {
            var tile = map.GetTile(pos);
            if (tile != null)
                lines.Add($"{label} {pos.x},{pos.y} {tile.name}");
        }
    }

    private static void AddObjects<T>(List<string> lines, System.Func<T, string> detail) where T : MonoBehaviour
    {
        foreach (var o in FindObjectsByType<T>(FindObjectsSortMode.None))
        {
            if (o == null)
                continue;

            var p = o.transform.position;
            string extra = detail != null ? detail(o) : "";
            lines.Add($"{typeof(T).Name} {p.x:F2},{p.y:F2} {extra}");
        }
    }

    private static int FirstDiff(List<string> a, List<string> b)
    {
        int n = Mathf.Min(a.Count, b.Count);
        for (int i = 0; i < n; i++)
        {
            if (a[i] != b[i])
                return i;
        }
        return a.Count == b.Count ? -1 : n;
    }

    [ContextMenu("3) 100 시드 연결성 테스트")]
    public void StressTest()
    {
        if (!ValidateRefs()) return;
        int passed = 0;
        int secretCount = 0;
        var failedSeeds = new List<int>();
        var exposedSeeds = new List<int>();
        for (int i = 0; i < stressTestCount; i++)
        {
            int seed = unchecked(runSeed + i * 7919);
            var rooms = generator.Generate(seed, depth, builder, painter);
            if (rooms != null && MapGraph.IsConnected(rooms)) passed++;
            else failedSeeds.Add(seed);

            if (rooms != null && rooms.Exists(r => r.type == RoomType.Secret))
                secretCount++;

            if (CountExposedSecretGates() > 0)
                exposedSeeds.Add(seed);
        }
        if (failedSeeds.Count == 0)
            Debug.Log($"[Stress] {passed}/{stressTestCount} PASS — 모두 entrance↔exit 연결됨");
        else
            Debug.LogError($"[Stress] {passed}/{stressTestCount} pass, 실패 시드: {string.Join(", ", failedSeeds)}");

        if (exposedSeeds.Count == 0)
            Debug.Log($"[Stress] 시크릿 방 {secretCount}/{stressTestCount}층 — 봉인 노출 0건");
        else
            Debug.LogError($"[Stress] 시크릿 봉인 노출 {exposedSeeds.Count}건, 시드: {string.Join(", ", exposedSeeds)}");
    }

    // 벽에 묻히지 않은 시크릿 봉인 칸 수 (통로 수직 양옆이 벽이어야 함)
    private int CountExposedSecretGates()
    {
        var wall = generator.Tilemaps != null ? generator.Tilemaps.wall : null;
        if (wall == null)
            return 0;

        var gates = generator.SecretGatewayCells;
        int bad = 0;
        foreach (var g in gates)
        {
            bool horizontal = gates.Contains(g + Vector2Int.left) || gates.Contains(g + Vector2Int.right);
            Vector2Int side = horizontal ? Vector2Int.up : Vector2Int.right;
            if (!wall.HasTile(new Vector3Int(g.x + side.x, g.y + side.y, 0)) || !wall.HasTile(new Vector3Int(g.x - side.x, g.y - side.y, 0)))
                bad++;
        }
        return bad;
    }

    private bool ValidateRefs()
    {
        if (generator == null) { Debug.LogError("Tester: MapGenerator 참조 없음"); return false; }
        if (builder == null) { Debug.LogError("Tester: LoopBuilder 에셋 없음"); return false; }
        if (painter == null) { Debug.LogError("Tester: DefaultPainter 에셋 없음"); return false; }
        return true;
    }

    private void Report(List<RoomData> rooms)
    {
        if (rooms == null) { Debug.LogError("Report: rooms null"); return; }
        int roomCount = 0, tunnelCount = 0;
        foreach (var r in rooms)
        {
            if (r.type == RoomType.Tunnel) tunnelCount++;
            else roomCount++;
        }
        bool connected = MapGraph.IsConnected(rooms);
        bool hasBoss = rooms.Exists(r => r.type == RoomType.Boss);
        var sb = new StringBuilder();
        sb.AppendLine($"[Map seed={runSeed} depth={depth}] 방 {roomCount} / 터널 {tunnelCount} / 연결 {(connected ? "OK" : "FAIL")}{(hasBoss ? " / BOSS 층" : "")}");
        foreach (var r in rooms)
        {
            if (r.type == RoomType.Tunnel) continue;
            sb.AppendLine(
                $"  - {r.type,-7} {r.sizeCategory,-6} bounds={r.bounds} cells={r.floorCells.Count} dist={r.distanceFromSafe} conn={r.connections.Count}");
        }
        Debug.Log(sb.ToString());
    }

}
