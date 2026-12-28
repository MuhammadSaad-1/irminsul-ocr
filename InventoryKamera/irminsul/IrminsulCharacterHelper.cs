// Copyright (c) 2026 Muhammad Saad (Irminsul-Opt)
// Licensed under the Apache License, Version 2.0. See LICENSE in the project root.

using NLog;
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Globalization;
using System.Text.RegularExpressions;
using System.Threading;

namespace InventoryKamera.Irminsul
{
    /// <summary>
    /// Fast character screen settle, zero-training Traveler/Wanderer bio detection,
    /// and direct fallback scanning of a character's equipped weapon on the Character -> Weapons tab.
    /// </summary>
    public static class IrminsulCharacterHelper
    {
        private static readonly Logger Logger = LogManager.GetCurrentClassLogger();

        private static readonly string[] TravelerBioMarkers =
        {
            "another world",
            "only kin",
            "find the seven",
            "traveled from another",
            "traveler from another",
            "embark on a journey"
        };

        private static readonly string[] TravelerConstellationMarkers =
        {
            "viator",
            "viatrix"
        };

        private static readonly string[] WandererBioMarkers =
        {
            "identity is a mystery",
            "wanders the world",
            "wandering puppet",
            "like a wanderer"
        };

        private static readonly string[] WandererConstellationMarkers =
        {
            "peregrinus"
        };

        /// <summary>
        /// Pure zero-training identification of custom-named Traveler or Wanderer using invariant
        /// Attributes bio text and/or Constellation title. Returns "Traveler", "Wanderer", or null.
        /// </summary>
        public static string IdentifyCustomCharacterFromBio(string attributesRightPaneText, string constellationTitleText = null)
        {
            string bio = NormalizeForMarkerMatch(attributesRightPaneText);
            string cons = NormalizeForMarkerMatch(constellationTitleText);

            if (!string.IsNullOrEmpty(bio))
            {
                for (int i = 0; i < TravelerBioMarkers.Length; i++)
                {
                    if (bio.Contains(TravelerBioMarkers[i])) return "Traveler";
                }
                for (int i = 0; i < WandererBioMarkers.Length; i++)
                {
                    if (bio.Contains(WandererBioMarkers[i])) return "Wanderer";
                }
            }

            if (!string.IsNullOrEmpty(cons))
            {
                for (int i = 0; i < TravelerConstellationMarkers.Length; i++)
                {
                    if (cons.Contains(TravelerConstellationMarkers[i])) return "Traveler";
                }
                for (int i = 0; i < WandererConstellationMarkers.Length; i++)
                {
                    if (cons.Contains(WandererConstellationMarkers[i])) return "Wanderer";
                }
            }

            return null;
        }

        private static string NormalizeForMarkerMatch(string text)
        {
            if (string.IsNullOrWhiteSpace(text)) return string.Empty;
            string lower = text.ToLowerInvariant();
            lower = Regex.Replace(lower, @"[^a-z0-9\s]", " ", RegexOptions.None, RegexTimeouts.RegexTimeout);
            return Regex.Replace(lower, @"\s+", " ", RegexOptions.None, RegexTimeouts.RegexTimeout).Trim();
        }

        /// <summary>
        /// Captures the Attributes right-pane bio area on the live Character screen to auto-detect
        /// custom-named Traveler (e.g. "Darkener") or Wanderer without requiring manual name input.
        /// </summary>
        internal static string TryIdentifyAndRegisterCustomCharacter(string rawOcrName, string element)
        {
            if (string.IsNullOrWhiteSpace(rawOcrName) || string.IsNullOrWhiteSpace(element)) return null;
            if (!GenshinProcesor.IsValidElement(element)) return null;

            try
            {
                // Right-pane bio area on 16:9 Character -> Attributes screen.
                var region = new Rectangle(
                    x: (int)(0.71 * Navigation.GetWidth()),
                    y: (int)(0.42 * Navigation.GetHeight()),
                    width: (int)(0.26 * Navigation.GetWidth()),
                    height: (int)(0.36 * Navigation.GetHeight()));

                string bioText;
                using (Bitmap capture = Navigation.CaptureRegion(region))
                using (Bitmap gray = GenshinProcesor.ConvertToGrayscale(capture))
                {
                    Bitmap inverted = gray;
                    GenshinProcesor.SetInvert(ref inverted);
                    bioText = GenshinProcesor.AnalyzeText(inverted);
                }

                string matched = IdentifyCustomCharacterFromBio(bioText);
                if (matched == "Traveler")
                {
                    Logger.Info("Auto-detected custom Traveler name '{0}' ({1}) via invariant Attributes bio.", rawOcrName, element);
                    GenshinProcesor.AssignTravelerName(rawOcrName);
                    return "Traveler";
                }
                if (matched == "Wanderer")
                {
                    Logger.Info("Auto-detected custom Wanderer name '{0}' ({1}) via invariant Attributes bio.", rawOcrName, element);
                    GenshinProcesor.UpdateCharacterName("wanderer", rawOcrName);
                    return "Wanderer";
                }
            }
            catch (ThreadAbortException) { throw; }
            catch (Exception ex)
            {
                Logger.Debug(ex, "Bio fallback identification failed for unresolved character '{0}'", rawOcrName);
            }

            return null;
        }

        /// <summary>
        /// Fast pixel-diff settle wait (~140-350ms total) replacing multi-second repeated full-screen Tesseract polling.
        /// </summary>
        internal static void WaitForRightPaneSettle(int initialDelayMs = 140, int maxWaitMs = 380)
        {
            Thread.Sleep(initialDelayMs);
            var sw = Stopwatch.StartNew();
            Rectangle sampleRegion = new Rectangle(
                x: (int)(0.72 * Navigation.GetWidth()),
                y: (int)(0.12 * Navigation.GetHeight()),
                width: (int)(0.24 * Navigation.GetWidth()),
                height: (int)(0.55 * Navigation.GetHeight()));

            Color[] prev = SampleGrid16(sampleRegion);
            while (sw.ElapsedMilliseconds < maxWaitMs)
            {
                Thread.Sleep(45);
                Color[] cur = SampleGrid16(sampleRegion);
                if (AveragePixelDiff(prev, cur) <= 4)
                {
                    return;
                }
                prev = cur;
            }
        }

        private static Color[] SampleGrid16(Rectangle region)
        {
            var samples = new Color[16];
            try
            {
                using (Bitmap bmp = Navigation.CaptureRegion(region))
                {
                    int idx = 0;
                    for (int r = 0; r < 4; r++)
                    {
                        int y = (int)((r + 0.5) * bmp.Height / 4.0);
                        for (int c = 0; c < 4; c++)
                        {
                            int x = (int)((c + 0.5) * bmp.Width / 4.0);
                            samples[idx++] = bmp.GetPixel(x, y);
                        }
                    }
                }
            }
            catch
            {
                // Ignore transient capture issues during settle polling
            }
            return samples;
        }

        private static int AveragePixelDiff(Color[] a, Color[] b)
        {
            if (a == null || b == null || a.Length != b.Length || a.Length == 0) return 255;
            int sum = 0;
            for (int i = 0; i < a.Length; i++)
            {
                sum += Math.Abs(a[i].R - b[i].R) + Math.Abs(a[i].G - b[i].G) + Math.Abs(a[i].B - b[i].B);
            }
            return sum / (a.Length * 3);
        }

        /// <summary>
        /// Pure parser for the Character -> Weapons right-side panel OCR text.
        /// Extracts weapon name (via <paramref name="resolveWeapon"/>), level, ascension, and refinement rank.
        /// </summary>
        public static bool ParseCharacterScreenWeaponText(
            string panelText,
            Func<string, string> resolveWeapon,
            out string weaponKey,
            out int level,
            out bool ascended,
            out int refinement)
        {
            weaponKey = null;
            level = -1;
            ascended = false;
            refinement = 1;

            if (string.IsNullOrWhiteSpace(panelText) || resolveWeapon == null) return false;

            string[] lines = panelText.Split(new[] { '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries);

            // 1. Parse level / maxLevel (e.g. "Lv. 1 / 20" or "Lv. 80/90")
            Match lvlMatch = Regex.Match(panelText, @"(?:Lv\.?\s*)?(\d{1,2})\s*/\s*(\d{2})",
                RegexOptions.IgnoreCase, RegexTimeouts.RegexTimeout);
            if (lvlMatch.Success
                && int.TryParse(lvlMatch.Groups[1].Value, NumberStyles.Integer, CultureInfo.InvariantCulture, out int parsedLvl)
                && int.TryParse(lvlMatch.Groups[2].Value, NumberStyles.Integer, CultureInfo.InvariantCulture, out int parsedMax)
                && parsedLvl >= 1 && parsedLvl <= 90)
            {
                int roundedMax = (int)Math.Round(parsedMax / 10.0, MidpointRounding.AwayFromZero) * 10;
                level = parsedLvl;
                ascended = 20 <= parsedLvl && parsedLvl < roundedMax;
            }

            // 2. Parse refinement rank (e.g. "Refinement Rank 5")
            Match refMatch = Regex.Match(panelText, @"Refinement\s*(?:Rank)?\s*([1-5])",
                RegexOptions.IgnoreCase, RegexTimeouts.RegexTimeout);
            if (refMatch.Success
                && int.TryParse(refMatch.Groups[1].Value, NumberStyles.Integer, CultureInfo.InvariantCulture, out int parsedRef))
            {
                refinement = parsedRef;
            }

            // 3. Resolve weapon name from top lines (joining first two lines handles 2-line titles)
            var candidates = new List<string>();
            int topLimit = Math.Min(4, lines.Length);
            for (int i = 0; i < topLimit; i++)
            {
                string cleaned = Regex.Replace(lines[i], @"[\W_]", string.Empty, RegexOptions.None, RegexTimeouts.RegexTimeout).ToLowerInvariant();
                if (cleaned.Length >= 3) candidates.Add(cleaned);
                if (i + 1 < topLimit)
                {
                    string joined = Regex.Replace(lines[i] + lines[i + 1], @"[\W_]", string.Empty, RegexOptions.None, RegexTimeouts.RegexTimeout).ToLowerInvariant();
                    if (joined.Length >= 5) candidates.Add(joined);
                }
            }

            for (int i = 0; i < candidates.Count; i++)
            {
                string resolved = resolveWeapon(candidates[i]);
                if (!string.IsNullOrWhiteSpace(resolved))
                {
                    weaponKey = resolved;
                    break;
                }
            }

            return !string.IsNullOrWhiteSpace(weaponKey) && level >= 1;
        }

        /// <summary>
        /// Fallback scanner invoked on the live Character screen only when a character had no equipped weapon
        /// matched from the main Weapons inventory scan (e.g., Lv.1-19 R5 TTDS / Favonius).
        /// Clicks the Character -> Weapons sub-tab once (~0.4s) and reads the actual equipped weapon.
        /// </summary>
        internal static Weapon TryScanCharacterEquippedWeapon(Character character, int nextWeaponId)
        {
            if (character == null || string.IsNullOrWhiteSpace(character.NameGOOD)) return null;
            try
            {
                double yRef = Navigation.GetAspectRatio() == new Size(8, 5) ? 800.0 : 720.0;
                // Weapons tab sits directly below Attributes (y=105) and above Artifacts (y=200) on the left sidebar.
                int tabX = (int)(170 / 1280.0 * Navigation.GetWidth());
                int tabY = (int)(155 / yRef * Navigation.GetHeight());
                Navigation.SetCursor(tabX, tabY);
                Navigation.Click();
                WaitForRightPaneSettle(160, 360);

                var panelRegion = new Rectangle(
                    x: (int)(0.71 * Navigation.GetWidth()),
                    y: (int)(0.08 * Navigation.GetHeight()),
                    width: (int)(0.26 * Navigation.GetWidth()),
                    height: (int)(0.42 * Navigation.GetHeight()));

                string panelText;
                int rarity = 3;
                using (Bitmap panel = Navigation.CaptureRegion(panelRegion))
                {
                    using (Bitmap gray = GenshinProcesor.ConvertToGrayscale(panel))
                    {
                        Bitmap inv = gray;
                        GenshinProcesor.SetInvert(ref inv);
                        panelText = GenshinProcesor.AnalyzeText(inv);
                    }
                }

                string weaponKey;
                int level;
                bool ascended;
                int refinement;
                if (ParseCharacterScreenWeaponText(panelText, s => GenshinProcesor.FindClosestWeapon(s),
                    out weaponKey, out level, out ascended, out refinement))
                {
                    // Return valid weapon with actual equipped character (rarity 3..5 valid; kqmsim uses key+level+refine).
                    var w = new Weapon(weaponKey, level, ascended, refinement, false, character.NameGOOD, nextWeaponId, rarity);
                    if (w.IsValid())
                    {
                        Logger.Info("        Read {0}'s equipped weapon directly from Character -> Weapons: {1} (Lv.{2}, R{3})",
                            character.NameGOOD, w.Name, w.Level, w.RefinementLevel);
                        return w;
                    }
                }
                else
                {
                    Logger.Debug("Could not parse equipped weapon from Character -> Weapons panel for {0}; OCR='{1}'",
                        character.NameGOOD, (panelText ?? string.Empty).Replace("\r", "").Replace("\n", " | "));
                }
            }
            catch (ThreadAbortException) { throw; }
            catch (Exception ex)
            {
                Logger.Debug(ex, "Character -> Weapons fallback read failed for {0}", character.NameGOOD);
            }
            return null;
        }
    }
}
