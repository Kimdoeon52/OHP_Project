using System.Collections.Generic;


// 시드 기반 생성을 위한 랜덤
public class DungeonRandom
{
    private System.Random rng;

    public int Seed { get; private set; }

    public int CallCount { get; private set; }

    public void Init(int seed)
    {
        Seed = seed;
        CallCount = 0;
        rng = new System.Random(seed);
    }

    public int Range(int minInclusive, int maxExclusive)
    {
        CallCount++;
        return rng.Next(minInclusive, maxExclusive);
    }

    public float Value()
    {
        CallCount++;
        return (float)rng.NextDouble();
    }

    public T Pick<T>(IList<T> list)
    {
        if (list == null || list.Count == 0) 
            return default;

        return list[Range(0, list.Count)];
    }

    public bool Chance(float probability)
    {
        return Value() < probability;
    }

    // 시드기반 맵 생성을 위해 층 + 시드로 시드값 생성
    public static int DeriveFloorSeed(int runSeed, int depth)
    {
        return runSeed ^ (depth * 31);
    }

    // 층 시드에서 용도별 독립 시드 파생
    public static int DeriveStreamSeed(int runSeed, int depth, RngStream stream)
    {
        unchecked
        {
            uint h = (uint)DeriveFloorSeed(runSeed, depth) ^ ((uint)stream * 0x9E3779B9u);
            h ^= h >> 16;
            h *= 0x85EBCA6Bu;
            h ^= h >> 13;
            h *= 0xC2B2AE35u;
            h ^= h >> 16;
            return (int)h;
        }
    }

    // 용도별 독립 스트림 생성
    public static DungeonRandom ForStream(int runSeed, int depth, RngStream stream)
    {
        var r = new DungeonRandom();
        r.Init(DeriveStreamSeed(runSeed, depth, stream));
        return r;
    }
}

// 스폰 단계별 난수 스트림 — 한 단계의 소비량이 다른 단계 결과에 영향 X
public enum RngStream { Enemy = 1, Key = 2, Chest = 3, Item = 4, Shop = 5, EnemyGear = 6 }
