// Copyright (c) 2026 Muhammad Saad (Irminsul-Opt)
// Licensed under the Apache License, Version 2.0. See LICENSE in the project root.

using NLog;
using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Imaging;
using System.Globalization;
using System.Runtime.InteropServices;
using System.Text.RegularExpressions;
using System.Threading;

namespace InventoryKamera.Irminsul
{
    /// <summary>Left-sidebar tabs on the Genshin Impact Character screen.</summary>
    public enum CharacterSidebarTab
    {
        None = 0,
        Attributes,
        Weapons,
        Artifacts,
        Constellation,
        Talents,
        Profile
    }

    /// <summary>
    /// Fast character screen settle, zero-training Traveler/Wanderer bio detection,
    /// and direct fallback scanning of a character's equipped weapon on the Character -> Weapons tab.
    /// </summary>
    public static class IrminsulCharacterHelper
    {
        private static readonly Logger Logger = LogManager.GetCurrentClassLogger();
        private static readonly int[] SidebarRowCenters = { 154, 224, 294, 364, 434, 504 };
        private static readonly CharacterSidebarTab[] SidebarRowTabs =
        {
            CharacterSidebarTab.Attributes,
            CharacterSidebarTab.Weapons,
            CharacterSidebarTab.Artifacts,
            CharacterSidebarTab.Constellation,
            CharacterSidebarTab.Talents,
            CharacterSidebarTab.Profile
        };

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

        private static readonly string[] NonCombatAvatarBioMarkers =
        {
            "manekin",
            "manekina",
            "mannequin",
            "miliastra wonderland",
            "miliastra",
            "pseudonym octavia",
            "octavia",
            "witch who uses",
            "mysteries sealed",
            "gifted at exploring"
        };

        /// <summary>Sentinel returned when a roster slot is a non-combat avatar (e.g., Miliastra Mannequin).</summary>
        public const string NonCombatAvatarSentinel = "__NonCombatAvatar__";

        /// <summary>
        /// Pure zero-training identification of custom-named Traveler, Wanderer, or non-combat Mannequin
        /// using invariant Attributes bio text and/or Constellation title.
        /// Returns "Traveler", "Wanderer", <see cref="NonCombatAvatarSentinel"/>, or null.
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
                for (int i = 0; i < NonCombatAvatarBioMarkers.Length; i++)
                {
                    if (bio.Contains(NonCombatAvatarBioMarkers[i])) return NonCombatAvatarSentinel;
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

                string lastBioText = string.Empty;
                string matched = null;

                // Up to 2 captures (180ms apart) so moving elemental sparkles clear off the bio text.
                for (int frameAttempt = 1; frameAttempt <= 2 && matched == null; frameAttempt++)
                {
                    if (frameAttempt > 1) Navigation.Wait(180);

                    using (Bitmap capture = Navigation.CaptureRegion(region))
                    {
                        // Pass 1: Raw RGB SparseText (reads white text over bright elemental backgrounds).
                        string rawText = GenshinProcesor.AnalyzeText(capture, Tesseract.PageSegMode.SparseText);
                        if (!string.IsNullOrWhiteSpace(rawText)) lastBioText = rawText;
                        matched = IdentifyCustomCharacterFromBio(rawText);

                        // Pass 2: 2x upscaled raw RGB SparseText (handles smaller windowed resolutions).
                        if (matched == null)
                        {
                            using (Bitmap scaled = GenshinProcesor.ResizeImage(capture, capture.Width * 2, capture.Height * 2))
                            {
                                string scaledText = GenshinProcesor.AnalyzeText(scaled, Tesseract.PageSegMode.SparseText);
                                if (!string.IsNullOrWhiteSpace(scaledText)) lastBioText = scaledText;
                                matched = IdentifyCustomCharacterFromBio(scaledText);
                            }
                        }

                        // Pass 3: Inverted grayscale SparseText (recovers contrast on very bright white/Anemo/Geo panes).
                        if (matched == null)
                        {
                            using (Bitmap gray = GenshinProcesor.ConvertToGrayscale(capture))
                            {
                                Bitmap inverted = gray;
                                GenshinProcesor.SetInvert(ref inverted);
                                string invText = GenshinProcesor.AnalyzeText(inverted, Tesseract.PageSegMode.SparseText);
                                if (!string.IsNullOrWhiteSpace(invText)) lastBioText = lastBioText + "\n" + invText;
                                matched = IdentifyCustomCharacterFromBio(invText);
                            }
                        }
                    }
                }

                Logger.Debug("Bio fallback OCR for '{0}' ({1}): '{2}'",
                    rawOcrName, element, (lastBioText ?? string.Empty).Replace("\r", "").Replace("\n", " | "));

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
                if (matched == NonCombatAvatarSentinel)
                {
                    Logger.Info("Identified non-combat Mannequin avatar '{0}' ({1}) via invariant Attributes bio; skipping without partial penalty.", rawOcrName, element);
                    return NonCombatAvatarSentinel;
                }
            }
            catch (ThreadAbortException) { throw; }
            catch (Exception ex)
            {
                Logger.Debug(ex, "Bio fallback identification failed for unresolved character '{0}'", rawOcrName);
            }

            return null;
        }

        private static double VerticalReference(Bitmap frame)
        {
            return (double)frame.Width / frame.Height >= 1.7 ? 1080.0 : 1200.0;
        }

        private static Rectangle TopRect(Bitmap frame, int refX, int refY, int refW, int refH)
        {
            double yRef = VerticalReference(frame);
            int x = (int)Math.Round(refX * frame.Width / 1920.0);
            int y = (int)Math.Round(refY * frame.Height / yRef);
            int w = Math.Max(1, (int)Math.Round(refW * frame.Width / 1920.0));
            int h = Math.Max(1, (int)Math.Round(refH * frame.Height / yRef));
            return Rectangle.Intersect(new Rectangle(x, y, w, h), new Rectangle(Point.Empty, frame.Size));
        }

        private static Rectangle DetailContentRegion(Bitmap frame)
        {
            return TopRect(frame, 35, 125, 430, 320);
        }

        private static Rectangle RightPaneRegion(Bitmap frame)
        {
            return Rectangle.Intersect(
                new Rectangle(
                    (int)(0.72 * frame.Width),
                    (int)(0.12 * frame.Height),
                    Math.Max(1, (int)(0.24 * frame.Width)),
                    Math.Max(1, (int)(0.55 * frame.Height))),
                new Rectangle(Point.Empty, frame.Size));
        }

        /// <summary>
        /// Pure <1ms pixel check (zero Tesseract OCR) for whether the dark Constellation or Talent
        /// detail overlay panel is currently open on the left side of the Character screen.
        /// Requires a sharp vertical edge into a smooth dark left drawer so background gradients
        /// and character silhouettes never falsely trigger Escape.
        /// </summary>
        public static bool IsDetailPanelOpen(Bitmap frame)
        {
            if (frame == null || frame.Width < 640 || frame.Height < 360) return false;
            double yRef = VerticalReference(frame);
            int offset = Math.Max(2, (int)Math.Round(3.0 * frame.Width / 1920.0));
            int innerOffset = offset * 3;
            for (int refX = 505; refX <= 575; refX += 5)
            {
                int x = (int)Math.Round(refX * frame.Width / 1920.0);
                if (x - innerOffset < 0 || x + offset >= frame.Width) continue;
                int matches = 0;
                int samples = 0;
                for (int refY = 60; refY <= 920; refY += 45)
                {
                    int y = (int)Math.Round(refY * frame.Height / yRef);
                    if (y < 0 || y >= frame.Height) continue;
                    Color inner = frame.GetPixel(x - innerOffset, y);
                    Color left = frame.GetPixel(x - offset, y);
                    Color right = frame.GetPixel(x + offset, y);
                    int leftMax = Math.Max(left.R, Math.Max(left.G, left.B));
                    int edgeDiff = Math.Abs(left.R - right.R) + Math.Abs(left.G - right.G) + Math.Abs(left.B - right.B);
                    int innerDiff = Math.Abs(inner.R - left.R) + Math.Abs(inner.G - left.G) + Math.Abs(inner.B - left.B);
                    if (leftMax < 165 && edgeDiff >= 15 && innerDiff <= 18 && edgeDiff > innerDiff) matches++;
                    samples++;
                }
                if (samples >= 12 && matches * 20 >= samples * 13) return true;
            }
            return false;
        }

        private static double BrightPixelFractionFast(Bitmap frame, Rectangle region, UiWhite white)
        {
            region = Rectangle.Intersect(region, new Rectangle(Point.Empty, frame.Size));
            if (region.Width < 1 || region.Height < 1) return 0;

            int bpp = Image.GetPixelFormatSize(frame.PixelFormat) / 8;
            if (bpp == 3 || bpp == 4)
            {
                BitmapData data = frame.LockBits(region, ImageLockMode.ReadOnly, frame.PixelFormat);
                try
                {
                    if (data.Stride > 0)
                    {
                        int copyBytes = data.Stride * (region.Height - 1) + region.Width * bpp;
                        byte[] bytes = new byte[copyBytes];
                        Marshal.Copy(data.Scan0, bytes, 0, copyBytes);
                        int bright = 0;
                        for (int y = 0; y < region.Height; y++)
                        {
                            int rowOffset = y * data.Stride;
                            for (int x = 0; x < region.Width; x++)
                            {
                                int idx = rowOffset + x * bpp;
                                if (white.Minimum(Color.FromArgb(bytes[idx + 2], bytes[idx + 1], bytes[idx])) >= 210)
                                    bright++;
                            }
                        }
                        return (double)bright / (region.Width * region.Height);
                    }
                }
                finally
                {
                    frame.UnlockBits(data);
                }
            }

            int fallbackBright = 0;
            for (int y = region.Top; y < region.Bottom; y++)
                for (int x = region.Left; x < region.Right; x++)
                    if (white.Minimum(frame.GetPixel(x, y)) >= 210) fallbackBright++;
            return (double)fallbackBright / (region.Width * region.Height);
        }

        /// <summary>
        /// Zero-OCR (~1ms) detector for which left-sidebar tab is currently selected on the Character screen.
        /// Uses the bright outlined diamond + white bold label markers (display-tint aware via UiWhite).
        /// Returns <see cref="CharacterSidebarTab.None"/> when a detail overlay covers the sidebar or state is ambiguous.
        /// </summary>
        public static CharacterSidebarTab DetectSelectedSidebarTab(Bitmap frame)
        {
            if (frame == null || frame.Width < 640 || frame.Height < 360) return CharacterSidebarTab.None;
            if (IsDetailPanelOpen(frame)) return CharacterSidebarTab.None;
            UiWhite white = CharacterScreenRecognizer.ReadUiWhite(frame);
            return DetectSelectedSidebarTab(frame, white, detailAlreadyChecked: true);
        }

        internal static CharacterSidebarTab DetectSelectedSidebarTab(Bitmap frame, UiWhite white, bool detailAlreadyChecked = false)
        {
            if (frame == null || frame.Width < 640 || frame.Height < 360) return CharacterSidebarTab.None;
            if (!detailAlreadyChecked && IsDetailPanelOpen(frame)) return CharacterSidebarTab.None;

            int qualifiedCount = 0;
            int matchedIdx = -1;

            for (int i = 0; i < SidebarRowCenters.Length; i++)
            {
                int cy = SidebarRowCenters[i];
                double marker = BrightPixelFractionFast(frame, TopRect(frame, 118, cy - 28, 22, 56), white);
                double label = BrightPixelFractionFast(frame, TopRect(frame, 143, cy - 28, 280, 56), white);
                if (marker >= 0.015 && label >= 0.025)
                {
                    qualifiedCount++;
                    matchedIdx = i;
                }
            }

            // Strictly mutually exclusive (matches CharacterScreenRecognizer): the old tab must
            // go dim and only the newly selected tab may hold the bright diamond + white label.
            return qualifiedCount == 1 && matchedIdx >= 0 ? SidebarRowTabs[matchedIdx] : CharacterSidebarTab.None;
        }

        /// <summary>Captures a compact strided RGB signature of a region for sub-millisecond change detection.</summary>
        public static byte[] SampleRegionSignature(Bitmap frame, Rectangle region, int cols = 48, int rows = 24)
        {
            if (frame == null || cols < 1 || rows < 1) return Array.Empty<byte>();
            region = Rectangle.Intersect(region, new Rectangle(Point.Empty, frame.Size));
            if (region.Width < 1 || region.Height < 1) return Array.Empty<byte>();

            var sig = new byte[cols * rows * 3];
            int bpp = Image.GetPixelFormatSize(frame.PixelFormat) / 8;
            if (bpp == 3 || bpp == 4)
            {
                BitmapData data = frame.LockBits(region, ImageLockMode.ReadOnly, frame.PixelFormat);
                try
                {
                    if (data.Stride > 0)
                    {
                        int copyBytes = data.Stride * (region.Height - 1) + region.Width * bpp;
                        byte[] bytes = new byte[copyBytes];
                        Marshal.Copy(data.Scan0, bytes, 0, copyBytes);
                        int outIdx = 0;
                        for (int r = 0; r < rows; r++)
                        {
                            int y = Math.Min(region.Height - 1, (int)((r + 0.5) * region.Height / rows));
                            int rowOffset = y * data.Stride;
                            for (int c = 0; c < cols; c++)
                            {
                                int x = Math.Min(region.Width - 1, (int)((c + 0.5) * region.Width / cols));
                                int px = rowOffset + x * bpp;
                                sig[outIdx++] = bytes[px + 2];
                                sig[outIdx++] = bytes[px + 1];
                                sig[outIdx++] = bytes[px];
                            }
                        }
                        return sig;
                    }
                }
                finally
                {
                    frame.UnlockBits(data);
                }
            }

            int fallbackIdx = 0;
            for (int r = 0; r < rows; r++)
            {
                int y = region.Top + Math.Min(region.Height - 1, (int)((r + 0.5) * region.Height / rows));
                for (int c = 0; c < cols; c++)
                {
                    int x = region.Left + Math.Min(region.Width - 1, (int)((c + 0.5) * region.Width / cols));
                    Color color = frame.GetPixel(x, y);
                    sig[fallbackIdx++] = color.R;
                    sig[fallbackIdx++] = color.G;
                    sig[fallbackIdx++] = color.B;
                }
            }
            return sig;
        }

        /// <summary>Returns true when enough sampled points in two region signatures differ above <paramref name="channelSumThreshold"/>.</summary>
        public static bool HasRegionChanged(byte[] before, byte[] after, double minChangedFraction = 0.015, int channelSumThreshold = 45)
        {
            if (before == null || after == null || before.Length != after.Length || before.Length < 3) return false;
            int totalPoints = before.Length / 3;
            int changed = 0;
            for (int i = 0; i < before.Length; i += 3)
            {
                int diff = Math.Abs(before[i] - after[i])
                    + Math.Abs(before[i + 1] - after[i + 1])
                    + Math.Abs(before[i + 2] - after[i + 2]);
                if (diff >= channelSumThreshold) changed++;
            }
            return (double)changed / totalPoints >= minChangedFraction;
        }

        private static int AverageSignatureDiff(byte[] a, byte[] b)
        {
            if (a == null || b == null || a.Length != b.Length || a.Length == 0) return 255;
            int sum = 0;
            for (int i = 0; i < a.Length; i++) sum += Math.Abs(a[i] - b[i]);
            return sum / a.Length;
        }

        private static void WaitForRightPaneSettle(Func<Bitmap> capture, Action<int> sleep,
            int initialDelayMs = 120, int maxPolls = 5, int pollIntervalMs = 45)
        {
            if (initialDelayMs > 0) sleep(initialDelayMs);
            byte[] prev;
            using (Bitmap first = capture())
                prev = SampleRegionSignature(first, RightPaneRegion(first), cols: 4, rows: 4);
            for (int poll = 0; poll < maxPolls; poll++)
            {
                sleep(pollIntervalMs);
                byte[] cur;
                using (Bitmap next = capture())
                    cur = SampleRegionSignature(next, RightPaneRegion(next), cols: 4, rows: 4);
                if (AverageSignatureDiff(prev, cur) <= 4) return;
                prev = cur;
            }
        }

        /// <summary>Closes an open Constellation/Talent detail panel via Escape only when positively visible.</summary>
        public static bool FastCloseDetail(
            Func<Bitmap> capture,
            Action pressEscape,
            Action<int> sleep,
            int pollTimeoutMs = 500,
            int pollIntervalMs = 40,
            int postCloseSettleMs = 70)
        {
            using (Bitmap initial = capture())
            {
                if (!IsDetailPanelOpen(initial)) return true;
            }

            int maxPolls = Math.Max(1, pollTimeoutMs / Math.Max(1, pollIntervalMs));
            for (int attempt = 1; attempt <= 2; attempt++)
            {
                pressEscape();
                for (int poll = 0; poll < maxPolls; poll++)
                {
                    sleep(pollIntervalMs);
                    using (Bitmap frame = capture())
                    {
                        if (!IsDetailPanelOpen(frame))
                        {
                            if (postCloseSettleMs > 0) sleep(postCloseSettleMs);
                            return true;
                        }
                    }
                }
                Logger.Warn("Fast CloseDetail did not observe detail panel close on attempt {0}/2", attempt);
            }
            return false;
        }

        /// <summary>
        /// Verified fast sidebar tab switch: skips clicking when already on <paramref name="targetTab"/>,
        /// closes any open detail overlay first, parks the cursor off the sidebar after clicking, and
        /// retries up to 3 times until <see cref="DetectSelectedSidebarTab"/> (or OCR fallback) confirms the switch.
        /// </summary>
        public static bool FastSelectSidebarTab(
            CharacterSidebarTab targetTab,
            Func<Bitmap> capture,
            Action click,
            Action pressEscape,
            Action parkCursor,
            Action<int> sleep,
            Func<bool> verifyFallback = null,
            int pollTimeoutMs = 560,
            int pollIntervalMs = 40)
        {
            FastCloseDetail(capture, pressEscape, sleep, pollTimeoutMs: 450, pollIntervalMs: pollIntervalMs);

            UiWhite uiWhite = UiWhite.Neutral;
            using (Bitmap initial = capture())
            {
                uiWhite = CharacterScreenRecognizer.ReadUiWhite(initial);
                if (targetTab != CharacterSidebarTab.None && DetectSelectedSidebarTab(initial, uiWhite) == targetTab)
                {
                    WaitForRightPaneSettle(capture, sleep, initialDelayMs: 50, maxPolls: 3, pollIntervalMs: 45);
                    return true;
                }
            }

            int maxPolls = Math.Max(1, pollTimeoutMs / Math.Max(1, pollIntervalMs));
            for (int attempt = 1; attempt <= 3; attempt++)
            {
                if (attempt > 1)
                    FastCloseDetail(capture, pressEscape, sleep, pollTimeoutMs: 450, pollIntervalMs: pollIntervalMs);

                click();
                // Keep the cursor on the clicked tab long enough (~75ms, 3-5 frames) for Unity's
                // EventSystem to commit OnPointerClick on MouseUp before parking the cursor away.
                sleep(75);
                parkCursor?.Invoke();
                sleep(50);

                CharacterSidebarTab lastObserved = CharacterSidebarTab.None;
                int consecutiveMatches = 0;
                for (int poll = 0; poll < maxPolls; poll++)
                {
                    using (Bitmap frame = capture())
                    {
                        lastObserved = DetectSelectedSidebarTab(frame, uiWhite);
                        if (targetTab != CharacterSidebarTab.None && lastObserved == targetTab)
                        {
                            consecutiveMatches++;
                            if (consecutiveMatches >= 2)
                            {
                                Logger.Debug("Fast SelectPane({0}) confirmed on attempt {1}/3 (poll {2})", targetTab, attempt, poll + 1);
                                WaitForRightPaneSettle(capture, sleep, initialDelayMs: 110, maxPolls: 5, pollIntervalMs: 45);
                                return true;
                            }
                        }
                        else
                        {
                            consecutiveMatches = 0;
                        }
                    }
                    sleep(pollIntervalMs);
                }

                Logger.Warn("Fast SelectPane({0}) did not confirm active sidebar tab on attempt {1}/3 (observed={2}); retrying",
                    targetTab, attempt, lastObserved);
                sleep(60);
            }

            if (verifyFallback != null && verifyFallback())
            {
                WaitForRightPaneSettle(capture, sleep, initialDelayMs: 120, maxPolls: 4, pollIntervalMs: 45);
                return true;
            }
            return false;
        }

        /// <summary>
        /// Verified fast Constellation/Talent detail click. When closed, confirms the detail panel opens
        /// (and aborts immediately if the screen is on the wrong base sidebar tab). When already open,
        /// confirms the left detail panel content pixels actually change before returning.
        /// </summary>
        public static bool FastClickDetail(
            CharacterSidebarTab expectedBaseTab,
            Func<Bitmap> capture,
            Action click,
            Action<int> sleep,
            Func<bool> verifyFallback = null,
            int pollTimeoutMs = 560,
            int pollIntervalMs = 40,
            int fadeInSettleMs = 110)
        {
            UiWhite unused;
            return FastClickDetail(expectedBaseTab, capture, click, sleep, out unused, verifyFallback,
                pollTimeoutMs, pollIntervalMs, fadeInSettleMs);
        }

        internal static bool FastClickDetail(
            CharacterSidebarTab expectedBaseTab,
            Func<Bitmap> capture,
            Action click,
            Action<int> sleep,
            out UiWhite detectedWhite,
            Func<bool> verifyFallback = null,
            int pollTimeoutMs = 560,
            int pollIntervalMs = 40,
            int fadeInSettleMs = 110)
        {
            bool wasOpen;
            byte[] beforeSig = null;
            using (Bitmap before = capture())
            {
                detectedWhite = CharacterScreenRecognizer.ReadUiWhite(before);
                wasOpen = IsDetailPanelOpen(before);
                if (wasOpen)
                {
                    beforeSig = SampleRegionSignature(before, DetailContentRegion(before));
                }
                else if (expectedBaseTab != CharacterSidebarTab.None)
                {
                    CharacterSidebarTab beforeTab = DetectSelectedSidebarTab(before, detectedWhite, detailAlreadyChecked: true);
                    if (beforeTab != CharacterSidebarTab.None && beforeTab != expectedBaseTab)
                    {
                        Logger.Warn("Fast ClickDetail expected base tab {0} before click but observed {1}; aborting without clicking",
                            expectedBaseTab, beforeTab);
                        return false;
                    }
                }
            }

            int openMaxPolls = Math.Max(1, pollTimeoutMs / Math.Max(1, pollIntervalMs));
            int switchMaxPolls = Math.Max(1, Math.Min(pollTimeoutMs, 400) / Math.Max(1, pollIntervalMs));

            for (int attempt = 1; attempt <= 3; attempt++)
            {
                click();

                if (!wasOpen)
                {
                    CharacterSidebarTab observedTab = CharacterSidebarTab.None;
                    for (int poll = 0; poll < openMaxPolls; poll++)
                    {
                        sleep(pollIntervalMs);
                        using (Bitmap frame = capture())
                        {
                            if (IsDetailPanelOpen(frame))
                            {
                                if (fadeInSettleMs > 0) sleep(fadeInSettleMs);
                                using (Bitmap settled = capture())
                                    detectedWhite = CharacterScreenRecognizer.ReadUiWhite(settled);
                                return true;
                            }
                            if (poll == openMaxPolls - 1)
                                observedTab = DetectSelectedSidebarTab(frame, detectedWhite, detailAlreadyChecked: true);
                        }
                    }

                    if (expectedBaseTab != CharacterSidebarTab.None
                        && observedTab != CharacterSidebarTab.None
                        && observedTab != expectedBaseTab)
                    {
                        Logger.Warn("Fast ClickDetail expected base tab {0} but observed {1}; aborting detail clicks",
                            expectedBaseTab, observedTab);
                        return false;
                    }

                    Logger.Warn("Fast ClickDetail did not open detail overlay on attempt {0}/3; retrying", attempt);
                    sleep(80);
                }
                else
                {
                    bool panelClosed = false;
                    for (int poll = 0; poll < switchMaxPolls; poll++)
                    {
                        sleep(pollIntervalMs);
                        using (Bitmap frame = capture())
                        {
                            if (!IsDetailPanelOpen(frame))
                            {
                                panelClosed = true;
                                break;
                            }
                            byte[] curSig = SampleRegionSignature(frame, DetailContentRegion(frame));
                            if (HasRegionChanged(beforeSig, curSig))
                            {
                                int switchSettle = Math.Min(fadeInSettleMs, 90);
                                if (switchSettle > 0) sleep(switchSettle);
                                using (Bitmap settled = capture())
                                    detectedWhite = CharacterScreenRecognizer.ReadUiWhite(settled);
                                return true;
                            }
                        }
                    }

                    if (panelClosed)
                    {
                        wasOpen = false;
                        beforeSig = null;
                        Logger.Warn("Fast ClickDetail observed overlay close during switch on attempt {0}/3; reopening", attempt);
                    }
                    else
                    {
                        Logger.Warn("Fast ClickDetail did not observe detail content change on attempt {0}/3; retrying", attempt);
                        sleep(60);
                    }
                }
            }

            if (verifyFallback != null && verifyFallback()) return true;
            return false;
        }

        /// <summary>
        /// Verified fast Next-character click: closes any open detail overlay first, then retries once
        /// if the top-left character header pixels do not change after clicking Next.
        /// </summary>
        public static bool FastNextCharacter(
            Func<Bitmap> capture,
            Action click,
            Action pressEscape,
            Action<int> sleep,
            int pollTimeoutMs = 560,
            int pollIntervalMs = 40)
        {
            FastCloseDetail(capture, pressEscape, sleep, pollTimeoutMs: 450, pollIntervalMs: pollIntervalMs);

            byte[] beforeHeader;
            using (Bitmap before = capture())
                beforeHeader = SampleRegionSignature(before, CharacterScraper.GetCharacterHeaderRegion(before.Size), cols: 48, rows: 12);

            int maxPolls = Math.Max(1, pollTimeoutMs / Math.Max(1, pollIntervalMs));
            for (int attempt = 1; attempt <= 2; attempt++)
            {
                click();
                for (int poll = 0; poll < maxPolls; poll++)
                {
                    sleep(pollIntervalMs);
                    using (Bitmap frame = capture())
                    {
                        byte[] curHeader = SampleRegionSignature(frame, CharacterScraper.GetCharacterHeaderRegion(frame.Size), cols: 48, rows: 12);
                        if (HasRegionChanged(beforeHeader, curHeader))
                        {
                            WaitForRightPaneSettle(capture, sleep, initialDelayMs: 130, maxPolls: 5, pollIntervalMs: 45);
                            return true;
                        }
                    }
                }
                Logger.Warn("Fast NextCharacter did not observe character header change on attempt {0}/2; retrying", attempt);
            }

            WaitForRightPaneSettle(capture, sleep, initialDelayMs: 150, maxPolls: 4, pollIntervalMs: 45);
            return false;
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

            // 3. Resolve weapon name from lines (joining adjacent lines handles 2-line titles,
            // and scanning up to 8 lines tolerates header/weapon-type lines above or below the title).
            var candidates = new List<string>();
            int topLimit = Math.Min(8, lines.Length);
            for (int i = 0; i < topLimit; i++)
            {
                string cleaned = Regex.Replace(lines[i], @"[\W_]", string.Empty, RegexOptions.None, RegexTimeouts.RegexTimeout).ToLowerInvariant();
                if (cleaned.Length >= 4) candidates.Add(cleaned);
                if (i + 1 < topLimit)
                {
                    string joined = Regex.Replace(lines[i] + lines[i + 1], @"[\W_]", string.Empty, RegexOptions.None, RegexTimeouts.RegexTimeout).ToLowerInvariant();
                    if (joined.Length >= 6) candidates.Add(joined);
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

        private static bool savedWeaponFallbackSample;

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
                bool switched = FastSelectSidebarTab(
                    CharacterSidebarTab.Weapons,
                    capture: () => Navigation.CaptureWindow(),
                    click: () =>
                    {
                        Navigation.SetCursor(tabX, tabY);
                        Navigation.Wait(80);
                        Navigation.ClickHeld(25);
                    },
                    pressEscape: () => Navigation.sim.Keyboard.KeyPress(Navigation.escapeKey),
                    parkCursor: () => Navigation.SetCursor((int)(0.975 * Navigation.GetWidth()), (int)(0.965 * Navigation.GetHeight())),
                    sleep: Navigation.Wait);
                if (!switched)
                {
                    Logger.Debug("Could not verify switch to Character -> Weapons tab for {0}; skipping equipped weapon fallback", character.NameGOOD);
                    return null;
                }

                var panelRegion = new Rectangle(
                    x: (int)(0.70 * Navigation.GetWidth()),
                    y: (int)(0.08 * Navigation.GetHeight()),
                    width: (int)(0.28 * Navigation.GetWidth()),
                    height: (int)(0.54 * Navigation.GetHeight()));

                string panelText = string.Empty;
                int rarity = 3;
                string weaponKey = null;
                int level = -1;
                bool ascended = false;
                int refinement = 1;
                bool parsed = false;

                // Up to 2 captures (220ms apart) so floating star/sparkle particles drift off the weapon title.
                for (int frameAttempt = 1; frameAttempt <= 2 && !parsed; frameAttempt++)
                {
                    if (frameAttempt > 1) Navigation.Wait(220);

                    using (Bitmap panel = Navigation.CaptureRegion(panelRegion))
                    {
                        // Pass 1: Raw RGB SparseText (reads white text over bright elemental backgrounds).
                        string rawText = GenshinProcesor.AnalyzeText(panel, Tesseract.PageSegMode.SparseText);
                        if (!string.IsNullOrWhiteSpace(rawText)) panelText = rawText;
                        parsed = ParseCharacterScreenWeaponText(rawText, s => GenshinProcesor.FindClosestWeapon(s),
                            out weaponKey, out level, out ascended, out refinement);

                        // Pass 2: 2x upscaled raw RGB SparseText for smaller windowed resolutions (e.g. 1600x900).
                        if (!parsed)
                        {
                            using (Bitmap scaled = GenshinProcesor.ResizeImage(panel, panel.Width * 2, panel.Height * 2))
                            {
                                string scaledText = GenshinProcesor.AnalyzeText(scaled, Tesseract.PageSegMode.SparseText);
                                if (!string.IsNullOrWhiteSpace(scaledText))
                                {
                                    panelText = scaledText;
                                    parsed = ParseCharacterScreenWeaponText(scaledText, s => GenshinProcesor.FindClosestWeapon(s),
                                        out weaponKey, out level, out ascended, out refinement);
                                }
                            }
                        }

                        // Pass 3: Inverted grayscale SparseText (recovers white text on bright Pyro/Anemo/Geo panels).
                        if (!parsed)
                        {
                            using (Bitmap gray = GenshinProcesor.ConvertToGrayscale(panel))
                            {
                                Bitmap inverted = gray;
                                GenshinProcesor.SetInvert(ref inverted);
                                string invText = GenshinProcesor.AnalyzeText(inverted, Tesseract.PageSegMode.SparseText);
                                if (!string.IsNullOrWhiteSpace(invText))
                                {
                                    panelText = invText;
                                    parsed = ParseCharacterScreenWeaponText(invText, s => GenshinProcesor.FindClosestWeapon(s),
                                        out weaponKey, out level, out ascended, out refinement);
                                }
                            }
                        }

                        if (!parsed && frameAttempt == 2 && !savedWeaponFallbackSample)
                        {
                            savedWeaponFallbackSample = true;
                            try
                            {
                                System.IO.Directory.CreateDirectory("./logging/characters");
                                panel.Save("./logging/characters/weapon_fallback_sample.png");
                            }
                            catch { }
                        }
                    }
                }

                if (parsed)
                {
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
