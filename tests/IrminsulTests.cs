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
        Assert(IrminsulCharacterHelper.IdentifyCustomCharacterFromBio("A Manekin gifted to you and Paimon by a witch who uses the pseudonym \"Octavia.\" Exploring Miliastra Wonderland.") == IrminsulCharacterHelper.NonCombatAvatarSentinel,
            "Mannequin bio must resolve to NonCombatAvatarSentinel");
        Assert(IrminsulCharacterHelper.IdentifyCustomCharacterFromBio("A Manekina gifted to explore the mysteries sealed within.") == IrminsulCharacterHelper.NonCombatAvatarSentinel,
            "Manekina bio must resolve to NonCombatAvatarSentinel regardless of custom name");
        Assert(IrminsulCharacterHelper.IdentifyCustomCharacterFromBio("A knight of Favonius patrolling Mondstadt.") == null,
            "Regular character bio must return null");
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
        using (var gradientScreen = new Bitmap(1600, 900))
        using (var detailScreen = new Bitmap(1600, 900))
        using (var hydroDetailScreen = new Bitmap(1600, 900))
        {
            using (Graphics g = Graphics.FromImage(baseScreen))
                g.Clear(Color.FromArgb(255, 80, 175, 210));
            Assert(!IrminsulCharacterHelper.IsDetailPanelOpen(baseScreen),
                "Base character screen without dark left panel must report closed");

            // Smooth horizontal Anemo-like gradient right across refX=505..575 (x=420..480)
            // where |left-right|>=18 and leftMax<165 must NOT trigger a false-positive detail edge
            using (Graphics g = Graphics.FromImage(gradientScreen))
            {
                for (int x = 0; x < gradientScreen.Width; x++)
                {
                    int t = Math.Max(0, x - 380);
                    int r = Math.Min(160, 20 + t);
                    int gr = Math.Min(160, 50 + t);
                    int b = Math.Min(160, 55 + t);
                    using (var pen = new Pen(Color.FromArgb(255, r, gr, b)))
                        g.DrawLine(pen, x, 0, x, gradientScreen.Height - 1);
                }
            }
            Assert(!IrminsulCharacterHelper.IsDetailPanelOpen(gradientScreen),
                "Smooth horizontal Anemo background gradient must not falsely trigger IsDetailPanelOpen");

            // Partial vertical edge (e.g. character cape spanning 50% height) must NOT trigger IsDetailPanelOpen
            using (var partialEdge = new Bitmap(1600, 900))
            {
                using (Graphics g = Graphics.FromImage(partialEdge))
                {
                    g.Clear(Color.FromArgb(255, 80, 175, 210));
                    using (var cape = new SolidBrush(Color.FromArgb(255, 45, 75, 80)))
                        g.FillRectangle(cape, 0, 250, 450, 400);
                }
                Assert(!IrminsulCharacterHelper.IsDetailPanelOpen(partialEdge),
                    "Partial-height silhouette edge must not falsely trigger IsDetailPanelOpen");
            }

            using (Graphics g = Graphics.FromImage(detailScreen))
            {
                g.Clear(Color.FromArgb(255, 80, 175, 210));
                using (var dark = new SolidBrush(Color.FromArgb(255, 38, 44, 62)))
                    g.FillRectangle(dark, 0, 0, 450, 900); // ~540/1920 * 1600 = 450px
            }
            Assert(IrminsulCharacterHelper.IsDetailPanelOpen(detailScreen),
                "Dark left detail overlay panel must report open");

            // Dark Hydro background with subtle dark detail drawer must still report open
            using (Graphics g = Graphics.FromImage(hydroDetailScreen))
            {
                g.Clear(Color.FromArgb(255, 44, 60, 95));
                using (var dark = new SolidBrush(Color.FromArgb(255, 34, 42, 64)))
                    g.FillRectangle(dark, 0, 0, 433, 900); // ~520/1920 * 1600 = 433px
            }
            Assert(IrminsulCharacterHelper.IsDetailPanelOpen(hydroDetailScreen),
                "Dark Hydro detail overlay with subtle border must still report open");
        }
    }

    private static Bitmap MakeCharacterFrame(
        int width,
        int height,
        CharacterSidebarTab selectedTab,
        bool detailOpen = false,
        int detailVariant = 0,
        int headerVariant = 0,
        Color? uiWhiteOverride = null)
    {
        var bmp = new Bitmap(width, height);
        bool wide = (double)width / height >= 1.7;
        double yRef = wide ? 1080.0 : 1200.0;
        Color white = uiWhiteOverride ?? Color.FromArgb(255, 245, 245, 245);
        Color muted = Color.FromArgb(255, 130, 155, 160);

        using (Graphics g = Graphics.FromImage(bmp))
        {
            // Anemo teal background (like Venti)
            g.Clear(Color.FromArgb(255, 42, 132, 136));

            // Top-right Mora counter in UI white so ReadUiWhite detects display tint on any tab
            using (var whiteBrush = new SolidBrush(white))
            {
                g.FillRectangle(whiteBrush,
                    (int)Math.Round(1600 * width / 1920.0),
                    (int)Math.Round(32 * height / yRef),
                    (int)Math.Round(120 * width / 1920.0),
                    (int)Math.Round(24 * height / yRef));

                // Top-left character header text bar that shifts by headerVariant
                int hdrX = (int)Math.Round((140 + (headerVariant % 5) * 42) * width / 1920.0);
                int hdrY = (int)Math.Round(28 * height / yRef);
                g.FillRectangle(whiteBrush, hdrX, hdrY,
                    (int)Math.Round(90 * width / 1920.0),
                    (int)Math.Round(24 * height / yRef));
            }

            if (detailOpen)
            {
                // Dark left detail overlay panel (edge at refX=520)
                int edgeX = (int)Math.Round(520 * width / 1920.0);
                using (var dark = new SolidBrush(Color.FromArgb(255, 38, 44, 62)))
                    g.FillRectangle(dark, 0, 0, edgeX, height);

                // Distinct title/description blocks per detailVariant (C1 vs C2, Talent 1 vs 2)
                using (var titleBrush = new SolidBrush(white))
                {
                    int blockY = (int)Math.Round((150 + (detailVariant % 4) * 55) * height / yRef);
                    int blockX = (int)Math.Round((55 + (detailVariant % 3) * 45) * width / 1920.0);
                    g.FillRectangle(titleBrush, blockX, blockY,
                        (int)Math.Round(220 * width / 1920.0),
                        (int)Math.Round(28 * height / yRef));
                }
            }
            else
            {
                int[] rowCenters = { 154, 224, 294, 364, 434, 504 };
                CharacterSidebarTab[] tabs =
                {
                    CharacterSidebarTab.Attributes,
                    CharacterSidebarTab.Weapons,
                    CharacterSidebarTab.Artifacts,
                    CharacterSidebarTab.Constellation,
                    CharacterSidebarTab.Talents,
                    CharacterSidebarTab.Profile
                };

                for (int i = 0; i < tabs.Length; i++)
                {
                    bool isSel = tabs[i] == selectedTab;
                    using (var brush = new SolidBrush(isSel ? white : muted))
                    {
                        int cy = (int)Math.Round(rowCenters[i] * height / yRef);
                        int markerX = (int)Math.Round(124 * width / 1920.0);
                        int markerW = Math.Max(4, (int)Math.Round((isSel ? 12 : 6) * width / 1920.0));
                        int markerH = Math.Max(4, (int)Math.Round((isSel ? 14 : 6) * height / yRef));
                        g.FillRectangle(brush, markerX, cy - markerH / 2, markerW, markerH);

                        int labelX = (int)Math.Round(160 * width / 1920.0);
                        int labelW = (int)Math.Round(130 * width / 1920.0);
                        int labelH = Math.Max(6, (int)Math.Round(18 * height / yRef));
                        g.FillRectangle(brush, labelX, cy - labelH / 2, labelW, labelH);
                    }
                }
            }
        }

        return bmp;
    }

    private static void TestSidebarTabDetection()
    {
        CharacterSidebarTab[] allTabs =
        {
            CharacterSidebarTab.Attributes,
            CharacterSidebarTab.Weapons,
            CharacterSidebarTab.Artifacts,
            CharacterSidebarTab.Constellation,
            CharacterSidebarTab.Talents,
            CharacterSidebarTab.Profile
        };

        for (int i = 0; i < allTabs.Length; i++)
        {
            using (var frame169 = MakeCharacterFrame(1600, 900, allTabs[i]))
            {
                Assert(IrminsulCharacterHelper.DetectSelectedSidebarTab(frame169) == allTabs[i],
                    "16:9 sidebar tab detection must identify " + allTabs[i]);
            }
        }

        // 16:10 resolution support
        using (var frame1610 = MakeCharacterFrame(1920, 1200, CharacterSidebarTab.Constellation))
        {
            Assert(IrminsulCharacterHelper.DetectSelectedSidebarTab(frame1610) == CharacterSidebarTab.Constellation,
                "16:10 sidebar tab detection must identify Constellation");
        }

        // Warm display tint (Night Light / blue light filter)
        using (var tinted = MakeCharacterFrame(1600, 900, CharacterSidebarTab.Talents,
            uiWhiteOverride: Color.FromArgb(255, 255, 225, 175)))
        {
            Assert(IrminsulCharacterHelper.DetectSelectedSidebarTab(tinted) == CharacterSidebarTab.Talents,
                "Warm display tint must still detect selected Talents tab");
        }

        // Open detail overlay hides the sidebar and must return None
        using (var detail = MakeCharacterFrame(1600, 900, CharacterSidebarTab.Constellation, detailOpen: true))
        {
            Assert(IrminsulCharacterHelper.DetectSelectedSidebarTab(detail) == CharacterSidebarTab.None,
                "Open detail overlay must report sidebar tab None");
        }

        // Blank / unselected screen returns None
        using (var blank = MakeCharacterFrame(1600, 900, CharacterSidebarTab.None))
        {
            Assert(IrminsulCharacterHelper.DetectSelectedSidebarTab(blank) == CharacterSidebarTab.None,
                "Screen with no selected sidebar marker must report None");
        }

        // Regression: while Attributes is selected, a bright press/hover flash on Constellation
        // (even brighter/wider than Attributes) must return None, NEVER falsely report Constellation!
        using (var dualHighlight = MakeCharacterFrame(1600, 900, CharacterSidebarTab.Attributes))
        {
            using (Graphics g = Graphics.FromImage(dualHighlight))
            using (var flash = new SolidBrush(Color.FromArgb(255, 255, 255, 255)))
            {
                // Paint bright wider Constellation marker + label on top of still-active Attributes
                int cy = (int)Math.Round(364 * 900 / 1080.0);
                g.FillRectangle(flash, (int)Math.Round(120 * 1600 / 1920.0), cy - 12, 16, 24);
                g.FillRectangle(flash, (int)Math.Round(155 * 1600 / 1920.0), cy - 12, 210, 24);
            }
            Assert(IrminsulCharacterHelper.DetectSelectedSidebarTab(dualHighlight) == CharacterSidebarTab.None,
                "Active Attributes + bright press flash on Constellation must be ambiguous (None), not Constellation");
        }
    }

    private static void TestFastNavigationStateMachine()
    {
        // 0. Regression: FastSelectSidebarTab must wait (>=50ms) AFTER click() BEFORE parkCursor()
        //    so Unity/Genshin processes MouseUp on the button instead of cancelling the click;
        //    and a 1-frame transient Constellation flash followed by Attributes must NOT confirm!
        {
            var events = new List<string>();
            int postClickSleepBeforePark = 0;
            bool clicked = false, parked = false;
            int pollsAfterClick = 0;
            CharacterSidebarTab currentTab = CharacterSidebarTab.Attributes;
            bool ok = IrminsulCharacterHelper.FastSelectSidebarTab(
                CharacterSidebarTab.Constellation,
                capture: () =>
                {
                    // Simulate a 1-frame transient flash on poll 1 of attempt 1, then back to Attributes;
                    // attempt 2 genuinely switches to Constellation and stays there.
                    if (clicked && pollsAfterClick == 0 && currentTab == CharacterSidebarTab.Attributes)
                    {
                        pollsAfterClick++;
                        return MakeCharacterFrame(1600, 900, CharacterSidebarTab.Constellation);
                    }
                    if (clicked) pollsAfterClick++;
                    return MakeCharacterFrame(1600, 900, currentTab);
                },
                click: () =>
                {
                    events.Add("click");
                    clicked = true;
                    parked = false;
                    if (events.FindAll(e => e == "click").Count >= 2)
                        currentTab = CharacterSidebarTab.Constellation;
                },
                pressEscape: () => { },
                parkCursor: () =>
                {
                    parked = true;
                    events.Add("park");
                },
                sleep: ms =>
                {
                    if (clicked && !parked) postClickSleepBeforePark += ms;
                },
                verifyFallback: null,
                pollTimeoutMs: 60,
                pollIntervalMs: 10);
            Assert(ok, "Must retry after 1-frame false flash and confirm genuine Constellation switch");
            Assert(events.FindAll(e => e == "click").Count == 2,
                "1-frame transient flash must NOT confirm Constellation; must retry once (clicks=" + events.FindAll(e => e == "click").Count + ")");
            Assert(postClickSleepBeforePark >= 50,
                "Must wait >=50ms after click() before parkCursor() so Unity commits MouseUp (waited=" + postClickSleepBeforePark + "ms)");
        }
        // 1. Venti regression: first Constellation click is dropped (stays on Attributes),
        //    second click switches to Constellation -> must retry and confirm Constellation!
        {
            CharacterSidebarTab currentTab = CharacterSidebarTab.Attributes;
            int clicks = 0, escapes = 0, parks = 0;
            bool ok = IrminsulCharacterHelper.FastSelectSidebarTab(
                CharacterSidebarTab.Constellation,
                capture: () => MakeCharacterFrame(1600, 900, currentTab),
                click: () => { clicks++; if (clicks >= 2) currentTab = CharacterSidebarTab.Constellation; },
                pressEscape: () => escapes++,
                parkCursor: () => parks++,
                sleep: _ => { },
                verifyFallback: null,
                pollTimeoutMs: 40,
                pollIntervalMs: 10);
            Assert(ok, "FastSelectSidebarTab must recover from a dropped click and switch to Constellation");
            Assert(clicks == 2, "Dropped first click must trigger exactly one retry (clicks=" + clicks + ")");
            Assert(parks == 2, "Cursor must park off sidebar after each click");
            Assert(escapes == 0, "Base screen tab switch must never press Escape");
        }

        // 2. Already on target tab (Attributes): zero redundant clicks
        {
            int clicks = 0, escapes = 0;
            bool ok = IrminsulCharacterHelper.FastSelectSidebarTab(
                CharacterSidebarTab.Attributes,
                capture: () => MakeCharacterFrame(1600, 900, CharacterSidebarTab.Attributes),
                click: () => clicks++,
                pressEscape: () => escapes++,
                parkCursor: () => { },
                sleep: _ => { },
                verifyFallback: null,
                pollTimeoutMs: 40,
                pollIntervalMs: 10);
            Assert(ok, "Already-selected tab should succeed immediately");
            Assert(clicks == 0 && escapes == 0, "Already-selected tab must send zero clicks and zero Escapes");
        }

        // 3. Open detail panel before SelectPane: closes via Escape, then clicks target tab
        {
            bool detailOpen = true;
            CharacterSidebarTab currentTab = CharacterSidebarTab.Constellation;
            int clicks = 0, escapes = 0;
            bool ok = IrminsulCharacterHelper.FastSelectSidebarTab(
                CharacterSidebarTab.Talents,
                capture: () => MakeCharacterFrame(1600, 900, currentTab, detailOpen),
                click: () => { clicks++; if (!detailOpen) currentTab = CharacterSidebarTab.Talents; },
                pressEscape: () => { escapes++; detailOpen = false; },
                parkCursor: () => { },
                sleep: _ => { },
                verifyFallback: null,
                pollTimeoutMs: 40,
                pollIntervalMs: 10);
            Assert(ok && escapes == 1 && clicks == 1 && currentTab == CharacterSidebarTab.Talents,
                "Open detail panel must close with Escape before switching to Talents");
        }

        // 4. Stuck on Attributes (every click fails and fallback OCR says false): must return false, NEVER silently proceed!
        {
            int clicks = 0, fallbackCalls = 0;
            bool ok = IrminsulCharacterHelper.FastSelectSidebarTab(
                CharacterSidebarTab.Constellation,
                capture: () => MakeCharacterFrame(1600, 900, CharacterSidebarTab.Attributes),
                click: () => clicks++,
                pressEscape: () => { },
                parkCursor: () => { },
                sleep: _ => { },
                verifyFallback: () => { fallbackCalls++; return false; },
                pollTimeoutMs: 25,
                pollIntervalMs: 10);
            Assert(!ok, "Stuck tab must return false rather than silently proceeding on Attributes");
            Assert(clicks == 3 && fallbackCalls == 1, "Stuck tab must retry 3 times then check OCR fallback once");
        }

        // 5. FastClickDetail: if accidentally on Attributes (wrong base tab), abort BEFORE even sending 1 stray click!
        {
            int clicks = 0;
            bool ok = IrminsulCharacterHelper.FastClickDetail(
                CharacterSidebarTab.Constellation,
                capture: () => MakeCharacterFrame(1600, 900, CharacterSidebarTab.Attributes, detailOpen: false),
                click: () => clicks++,
                sleep: _ => { },
                verifyFallback: null,
                pollTimeoutMs: 25,
                pollIntervalMs: 10);
            Assert(!ok, "ClickDetail on wrong base tab (Attributes) must fail");
            Assert(clicks == 0, "ClickDetail must abort before clicking when wrong base tab is detected (clicks=" + clicks + ")");
        }

        // 6. FastClickDetail: switching C1 -> C2 while detail panel is already open must verify content changed!
        {
            int clicks = 0;
            int variant = 0;
            bool ok = IrminsulCharacterHelper.FastClickDetail(
                CharacterSidebarTab.Constellation,
                capture: () => MakeCharacterFrame(1600, 900, CharacterSidebarTab.Constellation, detailOpen: true, detailVariant: variant),
                click: () => { clicks++; if (clicks >= 2) variant = 1; },
                sleep: _ => { },
                verifyFallback: null,
                pollTimeoutMs: 30,
                pollIntervalMs: 10);
            Assert(ok, "ClickDetail must succeed once C2 content actually changes");
            Assert(clicks == 2, "Dropped C2 click while C1 panel stays open must be detected and retried (clicks=" + clicks + ")");
        }

        // 7. FastClickDetail: if an already-open panel closes unexpectedly on click #1, retry reopens it
        {
            int clicks = 0;
            bool detailOpen = true;
            bool ok = IrminsulCharacterHelper.FastClickDetail(
                CharacterSidebarTab.Talents,
                capture: () => MakeCharacterFrame(1600, 900, CharacterSidebarTab.Talents, detailOpen: detailOpen, detailVariant: 0),
                click: () =>
                {
                    clicks++;
                    if (clicks == 1) detailOpen = false;
                    else detailOpen = true;
                },
                sleep: _ => { },
                verifyFallback: null,
                pollTimeoutMs: 30,
                pollIntervalMs: 10);
            Assert(ok && clicks == 2 && detailOpen, "ClickDetail must reopen if overlay unexpectedly closes during switch");
        }

        // 8. FastCloseDetail: never sends Escape on base screen; sends Escape when open and confirms closed
        {
            int escapesOnBase = 0;
            bool closedBase = IrminsulCharacterHelper.FastCloseDetail(
                capture: () => MakeCharacterFrame(1600, 900, CharacterSidebarTab.Attributes, detailOpen: false),
                pressEscape: () => escapesOnBase++,
                sleep: _ => { },
                pollTimeoutMs: 30,
                pollIntervalMs: 10);
            Assert(closedBase && escapesOnBase == 0, "FastCloseDetail must never send Escape when no detail overlay is open");

            int escapesOnOpen = 0;
            bool open = true;
            bool closedOpen = IrminsulCharacterHelper.FastCloseDetail(
                capture: () => MakeCharacterFrame(1600, 900, CharacterSidebarTab.Constellation, detailOpen: open),
                pressEscape: () => { escapesOnOpen++; open = false; },
                sleep: _ => { },
                pollTimeoutMs: 30,
                pollIntervalMs: 10);
            Assert(closedOpen && escapesOnOpen == 1 && !open, "FastCloseDetail must send one Escape when overlay is open");
        }

        // 9. FastNextCharacter: dropped Next click leaves header unchanged -> retries once until header changes
        {
            int clicks = 0, headerVariant = 0;
            bool ok = IrminsulCharacterHelper.FastNextCharacter(
                capture: () => MakeCharacterFrame(1600, 900, CharacterSidebarTab.Talents, headerVariant: headerVariant),
                click: () => { clicks++; if (clicks >= 2) headerVariant = 1; },
                pressEscape: () => { },
                sleep: _ => { },
                pollTimeoutMs: 30,
                pollIntervalMs: 10);
            Assert(ok && clicks == 2, "FastNextCharacter must retry when header pixels do not change after first click");
        }
    }

    public static int Main()
    {
        TestLoopbackUploadUrlValidation();
        TestScrollRowShiftAndDedup();
        TestTravelerAndWandererBioDetection();
        TestCharacterScreenWeaponParsing();
        TestDetailPanelEdgeAndLevelRange();
        TestSidebarTabDetection();
        TestFastNavigationStateMachine();
        Console.WriteLine("IrminsulTests OK ({0} assertions passed)", passed);
        return 0;
    }
}
