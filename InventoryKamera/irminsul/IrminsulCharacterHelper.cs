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
                // Right-pane bio area directly below Details button on 16:9 Character -> Attributes screen.
                var region = new Rectangle(
                    x: (int)(0.72 * Navigation.GetWidth()),
                    y: (int)(0.48 * Navigation.GetHeight()),
                    width: (int)(0.25 * Navigation.GetWidth()),
                    height: (int)(0.26 * Navigation.GetHeight()));

                string bioText;
                using (Bitmap capture = Navigation.CaptureRegion(region))
                {
                    // Raw RGB with SparseText matches CharacterScreenRecognizer.ReadRawText,
                    // which reliably reads white bio text over bright Cryo/Geo backgrounds.
                    bioText = GenshinProcesor.AnalyzeText(capture, Tesseract.PageSegMode.SparseText);
                    if (string.IsNullOrEmpty(IdentifyCustomCharacterFromBio(bioText)))
                    {
                        using (Bitmap gray = GenshinProcesor.ConvertToGrayscale(capture))
                        {
                            Bitmap inverted = gray;
                            GenshinProcesor.SetInvert(ref inverted);
                            string invText = GenshinProcesor.AnalyzeText(inverted, Tesseract.PageSegMode.SparseText);
                            if (!string.IsNullOrWhiteSpace(invText)) bioText = bioText + "\n" + invText;
                        }
                    }
                }

                Logger.Debug("Bio fallback OCR for '{0}' ({1}): '{2}'",
                    rawOcrName, element, (bioText ?? string.Empty).Replace("\r", "").Replace("\n", " | "));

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
        /// Pure <1ms pixel check (zero Tesseract OCR) for whether the dark Constellation or Talent
        /// detail overlay panel is currently open on the left side of the Character screen.
        /// Prevents fast navigation from ever sending Escape when no detail overlay is open.
        /// </summary>
        public static bool IsDetailPanelOpen(Bitmap frame)
        {
            if (frame == null || frame.Width < 640 || frame.Height < 360) return false;
            int offset = Math.Max(2, (int)Math.Round(3.0 * frame.Width / 1920.0));
            for (int refX = 490; refX <= 590; refX += 5)
            {
                int x = (int)Math.Round(refX * frame.Width / 1920.0);
                int matches = 0;
                int samples = 0;
                for (int refY = 60; refY <= 920; refY += 45)
                {
                    int y = (int)Math.Round(refY * frame.Height / 1080.0);
                    if (x - offset < 0 || x + offset >= frame.Width || y >= frame.Height) continue;
                    Color left = frame.GetPixel(x - offset, y);
                    Color right = frame.GetPixel(x + offset, y);
                    int leftMax = Math.Max(left.R, Math.Max(left.G, left.B));
                    int diff = Math.Abs(left.R - right.R) + Math.Abs(left.G - right.G) + Math.Abs(left.B - right.B);
                    if (leftMax < 185 && diff >= 15) matches++;
                    samples++;
                }
                if (samples >= 12 && matches * 2 >= samples) return true;
            }
            return false;
        }

        /// <summary>
        /// Captures the live game window and checks whether a Constellation/Talent detail panel is open.
        /// </summary>
        internal static bool IsLiveDetailPanelOpen()
        {
            try
            {
                using (Bitmap frame = Navigation.CaptureWindow())
                {
                    return IsDetailPanelOpen(frame);
                }
            }
            catch (ThreadAbortException) { throw; }
            catch
            {
                return false;
            }
        }

        /// <summary>
        /// Polls <see cref="IsLiveDetailPanelOpen"/> every 40ms until it matches <paramref name="expectedOpen"/>
        /// or <paramref name="timeoutMs"/> elapses.
        /// </summary>
        internal static bool WaitForDetailPanelState(bool expectedOpen, int timeoutMs = 500)
        {
            var sw = Stopwatch.StartNew();
            while (sw.ElapsedMilliseconds <= timeoutMs)
            {
                if (IsLiveDetailPanelOpen() == expectedOpen) return true;
                Thread.Sleep(40);
            }
            return IsLiveDetailPanelOpen() == expectedOpen;
        }

        /// <summary>
        /// Validates that a character's level falls within Genshin's legal ascension band for its max level cap.
        /// Rejects OCR glitches such as "90 1/90" -> (1, 90) so ScanLevel retries immediately.
        /// </summary>
        public static bool IsValidCharacterLevelPair(int level, int maximum)
        {
            int minLevel;
            switch (maximum)
            {
                case 20: minLevel = 1; break;
                case 40: minLevel = 20; break;
                case 50: minLevel = 40; break;
                case 60: minLevel = 50; break;
                case 70: minLevel = 60; break;
                case 80: minLevel = 70; break;
                case 90: minLevel = 80; break;
                case 100: minLevel = 90; break;
                default: return false;
            }
            return level >= minLevel && level <= maximum;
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
