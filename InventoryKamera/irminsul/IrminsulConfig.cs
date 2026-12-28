// Copyright (c) 2026 Muhammad Saad (Irminsul-Opt)
// Licensed under the Apache License, Version 2.0. See LICENSE in the project root.

using Newtonsoft.Json.Linq;
using NLog;
using System;
using System.Net.Http;
using System.Text;

namespace InventoryKamera.Irminsul
{
    /// <summary>
    /// Runtime options and secure loopback uploader for Irminsul-OCR.
    /// </summary>
    public static class IrminsulConfig
    {
        private static readonly Logger Logger = LogManager.GetCurrentClassLogger();

        /// <summary>Validated loopback URL for automatic GOOD JSON upload, or null when disabled.</summary>
        public static Uri UploadUrl { get; private set; }

        /// <summary>When true, uses fast single-pass roster traversal and pixel-diff settle (~2-3 min instead of 30+ min).</summary>
        public static bool FastCharacterScan { get; set; } = true;

        /// <summary>When true, never fabricates fake Lv.1 default 1-star weapons for characters without a scanned weapon.</summary>
        public static bool DisableFakeDefaultWeapons { get; set; } = true;

        /// <summary>When true, suppresses the stock "Upload to Genshin Optimizer" popup after scanning finishes.</summary>
        public static bool SuppressGenshinOptimizerPrompt { get; set; } = true;

        /// <summary>Parses command-line flags passed to Irminsul-OCR.</summary>
        public static void ParseArgs(string[] args)
        {
            UploadUrl = null;
            FastCharacterScan = true;
            DisableFakeDefaultWeapons = true;
            SuppressGenshinOptimizerPrompt = true;

            if (args == null || args.Length == 0) return;

            for (int i = 0; i < args.Length; i++)
            {
                string arg = args[i] ?? string.Empty;
                if (arg.Equals("--upload-url", StringComparison.OrdinalIgnoreCase) && i + 1 < args.Length)
                {
                    string raw = args[++i];
                    if (ValidateLoopbackUploadUrl(raw, out Uri parsed, out string error))
                    {
                        UploadUrl = parsed;
                        Logger.Info("Configured Irminsul auto-upload endpoint: {0}", parsed.AbsoluteUri);
                    }
                    else
                    {
                        Logger.Warn("Rejected --upload-url '{0}': {1}", raw, error);
                    }
                }
                else if (arg.StartsWith("--upload-url=", StringComparison.OrdinalIgnoreCase))
                {
                    string raw = arg.Substring("--upload-url=".Length);
                    if (ValidateLoopbackUploadUrl(raw, out Uri parsed, out string error))
                    {
                        UploadUrl = parsed;
                        Logger.Info("Configured Irminsul auto-upload endpoint: {0}", parsed.AbsoluteUri);
                    }
                    else
                    {
                        Logger.Warn("Rejected --upload-url '{0}': {1}", raw, error);
                    }
                }
                else if (arg.Equals("--strict-character-nav", StringComparison.OrdinalIgnoreCase))
                {
                    FastCharacterScan = false;
                }
                else if (arg.Equals("--allow-fake-weapons", StringComparison.OrdinalIgnoreCase))
                {
                    DisableFakeDefaultWeapons = false;
                }
                else if (arg.Equals("--show-go-prompt", StringComparison.OrdinalIgnoreCase))
                {
                    SuppressGenshinOptimizerPrompt = false;
                }
            }
        }

        /// <summary>
        /// Validates that an auto-upload URL targets only a local loopback Irminsul-Opt import endpoint.
        /// Prevents SSRF / credential leakage to non-localhost origins.
        /// </summary>
        public static bool ValidateLoopbackUploadUrl(string raw, out Uri validated, out string error)
        {
            validated = null;
            error = null;
            if (string.IsNullOrWhiteSpace(raw))
            {
                error = "URL is empty.";
                return false;
            }

            Uri uri;
            if (!Uri.TryCreate(raw.Trim(), UriKind.Absolute, out uri))
            {
                error = "URL is malformed.";
                return false;
            }

            if (!string.Equals(uri.Scheme, Uri.UriSchemeHttp, StringComparison.OrdinalIgnoreCase))
            {
                error = "Only http:// loopback URLs are allowed.";
                return false;
            }

            if (!string.IsNullOrEmpty(uri.UserInfo))
            {
                error = "UserInfo / credentials are not allowed in upload URL.";
                return false;
            }

            string host = uri.Host ?? string.Empty;
            bool isLoopback = host.Equals("127.0.0.1", StringComparison.OrdinalIgnoreCase)
                || host.Equals("localhost", StringComparison.OrdinalIgnoreCase);
            if (!isLoopback)
            {
                error = "Only 127.0.0.1 or localhost targets are permitted.";
                return false;
            }

            if (uri.Port < 1 || uri.Port > 65535)
            {
                error = "Invalid port.";
                return false;
            }

            string path = uri.AbsolutePath ?? string.Empty;
            if (!path.Equals("/api/inventory/import", StringComparison.Ordinal))
            {
                error = "Upload path must be exactly /api/inventory/import.";
                return false;
            }

            string query = (uri.Query ?? string.Empty).TrimStart('?');
            if (!string.IsNullOrEmpty(query)
                && !query.Equals("mode=replace", StringComparison.OrdinalIgnoreCase)
                && !query.Equals("mode=append", StringComparison.OrdinalIgnoreCase))
            {
                error = "Only mode=replace or mode=append query parameters are allowed.";
                return false;
            }

            validated = uri;
            return true;
        }

        /// <summary>
        /// Uploads the serialized GOOD JSON document to the configured loopback Irminsul-Opt server.
        /// </summary>
        public static bool TryUploadGoodJson(Good good, out string summary)
        {
            summary = null;
            if (UploadUrl == null || good == null) return false;

            try
            {
                string payload = good.ToString();
                using (var handler = new HttpClientHandler { UseProxy = false, AllowAutoRedirect = false })
                using (var client = new HttpClient(handler) { Timeout = TimeSpan.FromSeconds(20) })
                using (var content = new StringContent(payload, Encoding.UTF8, "application/json"))
                {
                    HttpResponseMessage response = client.PostAsync(UploadUrl, content).GetAwaiter().GetResult();
                    string body = response.Content.ReadAsStringAsync().GetAwaiter().GetResult();
                    if (!response.IsSuccessStatusCode)
                    {
                        summary = string.Format("Irminsul upload failed (HTTP {0}): {1}", (int)response.StatusCode, body);
                        Logger.Warn(summary);
                        return false;
                    }

                    try
                    {
                        JObject parsed = JObject.Parse(body);
                        string snap = (string)parsed["snapshot_id"] ?? "ok";
                        JToken counts = parsed["counts"];
                        int arts = counts != null ? (int)(counts["artifacts"] ?? 0) : 0;
                        int wpns = counts != null ? (int)(counts["weapons"] ?? 0) : 0;
                        int chars = counts != null ? (int)(counts["characters"] ?? 0) : 0;
                        summary = string.Format("Uploaded to Irminsul-Opt ({0}): {1} artifacts, {2} weapons, {3} characters", snap, arts, wpns, chars);
                    }
                    catch
                    {
                        summary = "Uploaded GOOD export to Irminsul-Opt.";
                    }

                    Logger.Info(summary);
                    return true;
                }
            }
            catch (Exception ex)
            {
                summary = "Irminsul auto-upload failed: " + ex.Message;
                Logger.Warn(ex, summary);
                return false;
            }
        }
    }
}
