// Copyright (c) 2026 Muhammad Saad (Irminsul-Opt)
// Licensed under the Apache License, Version 2.0. See LICENSE in the project root.

using InventoryKamera;
using InventoryKamera.Irminsul;
using System;
using System.Collections.Generic;
using System.Drawing;

internal static class IrminsulTests
{
    private static int passed;

    private static void Assert(bool condition, string message)
    {
        if (!condition) throw new InvalidOperationException("ASSERT FAILED: " + message);
        passed++;
    }

    private static Color[] MakeSolidCell(int r, int g, int b)
    {
        var pts = new Color[64];
        var c = Color.FromArgb(255, r, g, b);
        for (int i = 0; i < 64; i++) pts[i] = c;
        return pts;
    }

    private static Color[][] MakeDistinctPage(int cols, int rows, int startRowId)
    {
        var cells = new Color[cols * rows][];
        for (int r = 0; r < rows; r++)
        {
            int rowId = startRowId + r;
            for (int c = 0; c < cols; c++)
            {
                int seed = rowId * 37 + c * 19;
                cells[r * cols + c] = MakeSolidCell((seed * 7) % 240, (seed * 13) % 240, (seed * 29) % 240);
            }
        }
        return cells;
    }

    private static Artifact MakeArtifact(string set, string slot, int level, string mainStat, decimal cr, decimal cd, string loc = "")
    {
        var subs = new List<Artifact.SubStat>
        {
            new Artifact.SubStat { Stat = "critRate_", Value = cr },
            new Artifact.SubStat { Stat = "critDMG_", Value = cd }
        };
        return new Artifact(set, 5, level, slot, mainStat, subs, new List<Artifact.SubStat>(), loc, 0, true);
    }

    private static void TestLoopbackUploadUrlValidation()
    {
        Uri uri;
        string err;

        Assert(IrminsulConfig.ValidateLoopbackUploadUrl("http://127.0.0.1:8000/api/inventory/import", out uri, out err),
            "Valid 127.0.0.1 URL should pass");
        Assert(IrminsulConfig.ValidateLoopbackUploadUrl("http://localhost:9123/api/inventory/import?mode=replace", out uri, out err),
            "Valid localhost replace URL should pass");
        Assert(IrminsulConfig.ValidateLoopbackUploadUrl("http://127.0.0.1:8000/api/inventory/import?mode=append", out uri, out err),
            "Valid append URL should pass");

        string[] rejected =
        {
            "",
            "   ",
            "https://127.0.0.1:8000/api/inventory/import",
            "http://evil.example/api/inventory/import",
            "http://10.0.0.5:8000/api/inventory/import",
            "http://localhost:@evil.com/api/inventory/import",
            "http://user:pass@127.0.0.1:8000/api/inventory/import",
            "http://127.0.0.1:8000/api/inventory/launch-scanner",
            "http://127.0.0.1:8000/api/inventory/import?mode=drop_tables",
            "file:///C:/Windows/win.ini"
        };

        for (int i = 0; i < rejected.Length; i++)
        {
            Assert(!IrminsulConfig.ValidateLoopbackUploadUrl(rejected[i], out uri, out err),
                "Expected URL to be rejected: " + rejected[i]);
        }

        IrminsulConfig.ParseArgs(new[] { "--upload-url", "http://127.0.0.1:8000/api/inventory/import?mode=replace" });
        Assert(IrminsulConfig.UploadUrl != null && IrminsulConfig.UploadUrl.Port == 8000, "CLI --upload-url parsed");
        Assert(IrminsulConfig.FastCharacterScan && IrminsulConfig.DisableFakeDefaultWeapons && IrminsulConfig.SuppressGenshinOptimizerPrompt,
            "Irminsul defaults enabled");

        IrminsulConfig.ParseArgs(new[] { "--upload-url=http://evil.example/api/inventory/import", "--strict-character-nav" });
        Assert(IrminsulConfig.UploadUrl == null, "Malicious CLI --upload-url rejected");
        Assert(!IrminsulConfig.FastCharacterScan, "--strict-character-nav disables fast mode");
    }

    private static void TestScrollRowShiftAndDedup()
    {
        const int cols = 8;
        const int rows = 4;

        // 1. Clean 4-row scroll (no overlap)
        var page1 = MakeDistinctPage(cols, rows, 0);
        var page2Full = MakeDistinctPage(cols, rows, 4);
        Assert(IrminsulScrollTracker.DetectOverlappingRows(page1, page2Full, cols, rows) == 0,
            "Full 4-row scroll must report 0 overlapping rows");

        // 2. Partial 2-row scroll (bottom 2 rows of page1 appear at top 2 rows of page2)
        var page2Partial2 = MakeDistinctPage(cols, rows, 2);
        Assert(IrminsulScrollTracker.DetectOverlappingRows(page1, page2Partial2, cols, rows) == 2,
            "2-row overlap must be detected accurately");

        // 3. Partial 1-row overlap (scrolled 3 rows)
        var page2Partial1 = MakeDistinctPage(cols, rows, 3);
        Assert(IrminsulScrollTracker.DetectOverlappingRows(page1, page2Partial1, cols, rows) == 1,
            "1-row overlap must be detected accurately");

        // 4. Ambiguous grid (every card identical) must fail-inclusive (return 0, never drop rows)
        var uniform1 = new Color[cols * rows][];
        var uniform2 = new Color[cols * rows][];
        for (int i = 0; i < cols * rows; i++)
        {
            uniform1[i] = MakeSolidCell(120, 120, 120);
            uniform2[i] = MakeSolidCell(120, 120, 120);
        }
        Assert(IrminsulScrollTracker.DetectOverlappingRows(uniform1, uniform2, cols, rows) == 0,
            "Ambiguous uniform grid must fail-inclusive and return 0");

        // 5. Scroll-boundary deduplication
        var list = new List<Artifact>();
        var a1 = MakeArtifact("ScarletProof", "sands", 20, "eleMas", 7.0m, 14.8m, "YumemizukiMizuki");
        list.Add(a1);
        var a1Dup = MakeArtifact("ScarletProof", "sands", 20, "eleMas", 7.0m, 14.8m, "YumemizukiMizuki");
        Assert(IrminsulScrollTracker.IsScrollBoundaryDuplicate(list, a1Dup, 32),
            "Exact duplicate within scroll boundary window must be suppressed");

        var aDiff = MakeArtifact("ScarletProof", "sands", 20, "eleMas", 7.4m, 14.8m, "YumemizukiMizuki");
        Assert(!IrminsulScrollTracker.IsScrollBoundaryDuplicate(list, aDiff, 32),
            "Artifact with different substat must not be treated as duplicate");

        // Push 40 unrelated items so a1 falls outside the 32-item boundary window
        for (int i = 0; i < 40; i++)
        {
            list.Add(MakeArtifact("EmblemOfSeveredFate", "flower", 20, "hp", 3.1m + i * 0.1m, 7.0m));
        }
        Assert(!IrminsulScrollTracker.IsScrollBoundaryDuplicate(list, a1Dup, 32),
            "Genuine twin piece outside the adjacent boundary window must be preserved");
    }

    private static void TestTravelerAndWandererBioDetection()
    {
        // Real noisy OCR sample from a Cryo Traveler named "Darkener"
        string noisyDarkenerBio = "ar kener\nLevel 90 / 90\nMax HP 17,017\nA traveled from another world\nwho had their only kin taken\naway, forcing them to embark\nona gf to find The Seven.";
        Assert(IrminsulCharacterHelper.IdentifyCustomCharacterFromBio(noisyDarkenerBio) == "Traveler",
            "Noisy Traveler bio must auto-resolve to Traveler");

        Assert(IrminsulCharacterHelper.IdentifyCustomCharacterFromBio(null, "Viator") == "Traveler",
            "Viator constellation must resolve to Traveler");
        Assert(IrminsulCharacterHelper.IdentifyCustomCharacterFromBio(null, "Viatrix") == "Traveler",
            "Viatrix constellation must resolve to Traveler");
        Assert(IrminsulCharacterHelper.IdentifyCustomCharacterFromBio("A wayfaring figure whose identity is a mystery.") == "Wanderer",
            "Wanderer bio must resolve to Wanderer");
        Assert(IrminsulCharacterHelper.IdentifyCustomCharacterFromBio(null, "Peregrinus") == "Wanderer",
            "Peregrinus constellation must resolve to Wanderer");
        Assert(IrminsulCharacterHelper.IdentifyCustomCharacterFromBio("A mysterious mannequin from Miliastra Wonderland.") == null,
            "Mannequin bio must not match Traveler or Wanderer");
    }

    private static void TestCharacterScreenWeaponParsing()
    {
        Func<string, string> mockCatalog = k =>
        {
            if (k.Contains("thrillingtales")) return "ThrillingTalesOfDragonSlayers";
            if (k.Contains("favoniuswarbow")) return "FavoniusWarbow";
            return null;
        };

        string key;
        int lvl;
        bool asc;
        int refine;

        string ttdsText = "Thrilling Tales of\nDragon Slayers\nCatalyst\nLv. 1 / 20\nRefinement Rank 5";
        Assert(IrminsulCharacterHelper.ParseCharacterScreenWeaponText(ttdsText, mockCatalog, out key, out lvl, out asc, out refine),
            "Two-line Lv.1 R5 TTDS panel should parse");
        Assert(key == "ThrillingTalesOfDragonSlayers" && lvl == 1 && !asc && refine == 5,
            "Parsed TTDS fields exact");

        string favText = "Favonius Warbow\nBow\nLv. 80 / 90\nRefinement Rank 3";
        Assert(IrminsulCharacterHelper.ParseCharacterScreenWeaponText(favText, mockCatalog, out key, out lvl, out asc, out refine),
            "Lv.80/90 ascended R3 Favonius panel should parse");
        Assert(key == "FavoniusWarbow" && lvl == 80 && asc && refine == 3,
            "Parsed Favonius fields exact");
    }

    private static void TestDetailPanelEdgeAndLevelRange()
    {
        // Level ascension band rejects OCR glitch "1 / 90" while accepting valid caps
        Assert(!IrminsulCharacterHelper.IsValidCharacterLevelPair(1, 90), "1/90 must be rejected");
        Assert(!IrminsulCharacterHelper.IsValidCharacterLevelPair(50, 90), "50/90 must be rejected");
        Assert(IrminsulCharacterHelper.IsValidCharacterLevelPair(90, 90), "90/90 valid");
        Assert(IrminsulCharacterHelper.IsValidCharacterLevelPair(80, 90), "80/90 ascended valid");
        Assert(IrminsulCharacterHelper.IsValidCharacterLevelPair(1, 20), "1/20 valid");
        Assert(IrminsulCharacterHelper.IsValidCharacterLevelPair(40, 50), "40/50 ascended valid");

        // Synthetic 1600x900 frames: base cyan character screen (no detail edge) vs dark left overlay panel
        using (var baseScreen = new Bitmap(1600, 900))
        using (var detailScreen = new Bitmap(1600, 900))
        {
            using (Graphics g = Graphics.FromImage(baseScreen))
                g.Clear(Color.FromArgb(255, 80, 175, 210));
            Assert(!IrminsulCharacterHelper.IsDetailPanelOpen(baseScreen),
                "Base character screen without dark left panel must report closed");

            using (Graphics g = Graphics.FromImage(detailScreen))
            {
                g.Clear(Color.FromArgb(255, 80, 175, 210));
                using (var dark = new SolidBrush(Color.FromArgb(255, 38, 44, 62)))
                    g.FillRectangle(dark, 0, 0, 450, 900); // ~540/1920 * 1600 = 450px
            }
            Assert(IrminsulCharacterHelper.IsDetailPanelOpen(detailScreen),
                "Dark left detail overlay panel must report open");
        }
    }

    public static int Main()
    {
        TestLoopbackUploadUrlValidation();
        TestScrollRowShiftAndDedup();
        TestTravelerAndWandererBioDetection();
        TestCharacterScreenWeaponParsing();
        TestDetailPanelEdgeAndLevelRange();
        Console.WriteLine("IrminsulTests OK ({0} assertions passed)", passed);
        return 0;
    }
}
