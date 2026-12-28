// Copyright (c) 2026 Muhammad Saad (Irminsul-Opt)
// Licensed under the Apache License, Version 2.0. See LICENSE in the project root.

using System;
using System.Collections.Generic;
using System.Drawing;

namespace InventoryKamera.Irminsul
{
    /// <summary>
    /// Pixel-verified scroll row-shift detector and scroll-boundary artifact deduplicator.
    /// Guarantees we never silently skip unscanned rows due to selection-border misdetection.
    /// </summary>
    public static class IrminsulScrollTracker
    {
        // Average per-channel RGB distance (0..255) below which two 8x8 cell samples count as identical cards.
        private const int CellMatchDistance = 12;

        // Require at least 75% of cards in every overlapping row to match.
        private const double MinRowMatchRatio = 0.75;

        /// <summary>
        /// Measures how many top rows of <paramref name="currentCells"/> unambiguously duplicate the
        /// bottom rows of <paramref name="previousCells"/>.
        /// Returns 0 whenever a shift is ambiguous or full-page (fail-inclusive: never skip uncertain rows).
        /// </summary>
        public static int DetectOverlappingRows(Color[][] previousCells, Color[][] currentCells, int cols, int rows)
        {
            if (previousCells == null || currentCells == null || cols <= 0 || rows <= 1) return 0;
            int expected = cols * rows;
            if (previousCells.Length < expected || currentCells.Length < expected) return 0;

            int matchedOverlap = 0;
            int matchingShifts = 0;

            for (int overlap = rows - 1; overlap >= 1; overlap--)
            {
                bool allRowsMatch = true;

                for (int r = 0; r < overlap; r++)
                {
                    int prevRow = (rows - overlap) + r;
                    int curRow = r;
                    int rowMatched = 0;

                    for (int c = 0; c < cols; c++)
                    {
                        Color[] prevCell = previousCells[prevRow * cols + c];
                        Color[] curCell = currentCells[curRow * cols + c];
                        if (CellDistance(prevCell, curCell) <= CellMatchDistance)
                        {
                            rowMatched++;
                        }
                    }

                    if ((double)rowMatched / cols < MinRowMatchRatio)
                    {
                        allRowsMatch = false;
                        break;
                    }
                }

                if (allRowsMatch)
                {
                    matchedOverlap = overlap;
                    matchingShifts++;
                }
            }

            // Only skip overlapping rows when EXACTLY ONE candidate shift matches cleanly.
            // If 0 or 2+ shifts match (e.g., identical-looking thumbnail rows), fail-inclusive
            // by returning 0 so we scan and content-deduplicate rather than risk skipping pieces.
            return matchingShifts == 1 ? matchedOverlap : 0;
        }

        /// <summary>
        /// Checks whether <paramref name="candidate"/> is an exact duplicate of an artifact recorded
        /// within the last <paramref name="boundaryWindow"/> entries (e.g., from a fail-inclusive overlapping row scan).
        /// Keeps genuine twin pieces elsewhere in the inventory intact.
        /// </summary>
        public static bool IsScrollBoundaryDuplicate(IList<Artifact> recorded, Artifact candidate, int boundaryWindow = 32)
        {
            if (recorded == null || candidate == null || recorded.Count == 0 || boundaryWindow <= 0) return false;
            int start = Math.Max(0, recorded.Count - boundaryWindow);
            for (int i = recorded.Count - 1; i >= start; i--)
            {
                if (SameArtifactContent(recorded[i], candidate))
                {
                    return true;
                }
            }
            return false;
        }

        private static bool SameArtifactContent(Artifact a, Artifact b)
        {
            if (a == null || b == null) return false;
            if (!string.Equals(a.SetName, b.SetName, StringComparison.Ordinal)) return false;
            if (!string.Equals(a.GearSlot, b.GearSlot, StringComparison.Ordinal)) return false;
            if (a.Rarity != b.Rarity || a.Level != b.Level || a.Lock != b.Lock) return false;
            if (!string.Equals(a.MainStat, b.MainStat, StringComparison.Ordinal)) return false;
            if (!string.Equals(a.EquippedCharacter ?? string.Empty, b.EquippedCharacter ?? string.Empty, StringComparison.Ordinal)) return false;

            var subsA = a.SubStats;
            var subsB = b.SubStats;
            if (subsA == null || subsB == null || subsA.Count != subsB.Count) return false;
            for (int i = 0; i < subsA.Count; i++)
            {
                if (!string.Equals(subsA[i].Stat ?? string.Empty, subsB[i].Stat ?? string.Empty, StringComparison.Ordinal))
                    return false;
                if (Math.Abs(subsA[i].Value - subsB[i].Value) > 0.01m)
                    return false;
            }
            return true;
        }

        private static int CellDistance(Color[] a, Color[] b)
        {
            if (a == null || b == null || a.Length == 0 || a.Length != b.Length) return 255;
            int sum = 0;
            for (int i = 0; i < a.Length; i++)
            {
                sum += Math.Abs(a[i].R - b[i].R) + Math.Abs(a[i].G - b[i].G) + Math.Abs(a[i].B - b[i].B);
            }
            return sum / (a.Length * 3);
        }
    }
}
