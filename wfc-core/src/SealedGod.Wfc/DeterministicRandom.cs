using System;
using System.Collections.Generic;

namespace SealedGod.Wfc
{
    /// <summary>SplitMix64 with fixed integer operations; no System.Random/runtime-dependent stream.</summary>
    public sealed class DeterministicRandom
    {
        private ulong state;
        public DeterministicRandom(uint seed) { state = seed; }
        public ulong NextUInt64()
        {
            unchecked
            {
                ulong z = (state += 0x9E3779B97F4A7C15UL);
                z = (z ^ (z >> 30)) * 0xBF58476D1CE4E5B9UL;
                z = (z ^ (z >> 27)) * 0x94D049BB133111EBUL;
                return z ^ (z >> 31);
            }
        }
        public int NextInt(int exclusiveMax)
        {
            if (exclusiveMax <= 0) throw new ArgumentOutOfRangeException(nameof(exclusiveMax));
            uint bound = (uint)exclusiveMax, threshold = unchecked(0u - bound) % bound;
            uint value;
            do { value = (uint)(NextUInt64() >> 32); } while (value < threshold);
            return (int)(value % bound);
        }
        public double NextDouble() => (NextUInt64() >> 11) * (1.0 / 9007199254740992.0);
        public static uint AttemptSeed(uint baseSeed, int attemptIndex)
        {
            if (attemptIndex < 0) throw new ArgumentOutOfRangeException(nameof(attemptIndex));
            return unchecked(baseSeed + (uint)attemptIndex * 0x9E3779B9u);
        }
    }

    public static class WeightedChoice
    {
        public static int Choose(TileRegistry registry, IReadOnlyList<int> candidates, DeterministicRandom random)
        {
            if (registry == null || candidates == null || random == null) throw new ArgumentNullException();
            if (candidates.Count == 0) throw new ArgumentException("Cannot choose from an empty domain.");
            double total = 0;
            var seen = new HashSet<int>();
            foreach (int candidate in candidates)
            {
                if (candidate < 0 || candidate >= registry.Count || !seen.Add(candidate))
                    throw new ArgumentException("Candidate indices must be valid and unique.");
                total += registry[candidate].Weight;
            }
            double sample = random.NextDouble() * total, cumulative = 0;
            foreach (int candidate in candidates)
            {
                cumulative += registry[candidate].Weight;
                if (sample < cumulative) return candidate;
            }
            // Floating-point rounding may put sample exactly on the total; remain inside the domain.
            return candidates[candidates.Count - 1];
        }
    }
}
