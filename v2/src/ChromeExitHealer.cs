using System;
using System.Collections.Generic;
using System.IO;
using System.Text;

namespace KillChrome
{
    internal sealed class JsonPatchEdit
    {
        public int Start;
        public int End;
        public string Replacement;
    }

    internal static class ChromeExitHealer
    {
        public static string GetDefaultUserDataDir()
        {
            string localAppData = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
            return NormalizeDirPath(Path.Combine(localAppData, @"Google\Chrome\User Data"));
        }

        public static string NormalizeDirPath(string path)
        {
            if (string.IsNullOrEmpty(path))
            {
                return string.Empty;
            }
            try
            {
                string full = Path.GetFullPath(path.Trim());
                string root = Path.GetPathRoot(full);
                if (!string.IsNullOrEmpty(root) && string.Equals(full, root, StringComparison.OrdinalIgnoreCase))
                {
                    return full;
                }
                return full.TrimEnd('\\', '/');
            }
            catch
            {
                return path.Trim().TrimEnd('\\', '/');
            }
        }

        private static List<string> SplitWindowsArgs(string cmdLine)
        {
            List<string> args = new List<string>();
            if (string.IsNullOrEmpty(cmdLine))
            {
                return args;
            }

            int i = 0;
            int n = cmdLine.Length;
            while (i < n)
            {
                while (i < n && char.IsWhiteSpace(cmdLine[i]))
                {
                    i++;
                }
                if (i >= n)
                {
                    break;
                }

                StringBuilder sb = new StringBuilder();
                bool inQuotes = false;
                while (i < n)
                {
                    char c = cmdLine[i];
                    if (c == '"')
                    {
                        inQuotes = !inQuotes;
                        i++;
                        continue;
                    }
                    if (!inQuotes && char.IsWhiteSpace(c))
                    {
                        break;
                    }
                    sb.Append(c);
                    i++;
                }
                args.Add(sb.ToString());
            }
            return args;
        }

        public static string ResolveUserDataDir(string cmdLine)
        {
            List<string> args = SplitWindowsArgs(cmdLine);
            for (int i = 1; i < args.Count; i++)
            {
                string arg = args[i];
                if (arg.StartsWith("--user-data-dir=", StringComparison.OrdinalIgnoreCase))
                {
                    string val = arg.Substring("--user-data-dir=".Length).Trim();
                    if (!string.IsNullOrEmpty(val))
                    {
                        return NormalizeDirPath(val);
                    }
                }
                else if (string.Equals(arg, "--user-data-dir", StringComparison.OrdinalIgnoreCase) && i + 1 < args.Count)
                {
                    string next = args[i + 1].Trim();
                    if (!string.IsNullOrEmpty(next) && !next.StartsWith("--", StringComparison.Ordinal))
                    {
                        return NormalizeDirPath(next);
                    }
                }
            }
            return GetDefaultUserDataDir();
        }

        public static bool IsUserDataDirInUse(string userDataDir, List<ProcessSnapshot> liveProcs)
        {
            string targetNorm = NormalizeDirPath(userDataDir);
            if (string.IsNullOrEmpty(targetNorm))
            {
                return true;
            }

            if (liveProcs != null)
            {
                for (int i = 0; i < liveProcs.Count; i++)
                {
                    ProcessSnapshot proc = liveProcs[i];
                    if (string.IsNullOrEmpty(proc.CommandLine))
                    {
                        // Fail-safe: unreadable command line might share this User Data dir.
                        return true;
                    }
                    bool hasTypeFlag = ReaperEngine.HasTypeFlag(proc.CommandLine);
                    bool hasExplicitDir = proc.CommandLine.IndexOf("--user-data-dir", StringComparison.OrdinalIgnoreCase) >= 0;
                    if (!hasTypeFlag || hasExplicitDir)
                    {
                        string procDir = ResolveUserDataDir(proc.CommandLine);
                        if (string.Equals(procDir, targetNorm, StringComparison.OrdinalIgnoreCase))
                        {
                            return true;
                        }
                    }
                }
            }

            string lockFile = Path.Combine(targetNorm, "lockfile");
            if (File.Exists(lockFile))
            {
                try
                {
                    using (FileStream fs = new FileStream(lockFile, FileMode.Open, FileAccess.ReadWrite, FileShare.None))
                    {
                    }
                }
                catch
                {
                    return true;
                }
            }
            return false;
        }

        private static int SkipWhitespace(string json, int pos)
        {
            while (pos < json.Length && char.IsWhiteSpace(json[pos]))
            {
                pos++;
            }
            return pos;
        }

        private static bool ReadJsonStringToken(string json, int startPos, out int endPos, out string decoded)
        {
            endPos = -1;
            decoded = null;
            if (startPos < 0 || startPos >= json.Length || json[startPos] != '"')
            {
                return false;
            }

            StringBuilder sb = new StringBuilder();
            int i = startPos + 1;
            while (i < json.Length)
            {
                char ch = json[i];
                if (ch == '"')
                {
                    endPos = i + 1;
                    decoded = sb.ToString();
                    return true;
                }
                if (ch == '\\')
                {
                    if (i + 1 >= json.Length)
                    {
                        return false;
                    }
                    char esc = json[i + 1];
                    sb.Append(esc);
                    i += 2;
                    continue;
                }
                sb.Append(ch);
                i++;
            }
            return false;
        }

        private static int FindValueEnd(string json, int pos)
        {
            if (pos < 0 || pos >= json.Length)
            {
                return -1;
            }

            char first = json[pos];
            if (first == '"')
            {
                int strEnd;
                string dummy;
                return ReadJsonStringToken(json, pos, out strEnd, out dummy) ? strEnd : -1;
            }

            if (first == '{' || first == '[')
            {
                int depth = 0;
                bool inString = false;
                int i = pos;
                while (i < json.Length)
                {
                    char ch = json[i];
                    if (inString)
                    {
                        if (ch == '\\')
                        {
                            if (i + 1 >= json.Length)
                            {
                                return -1;
                            }
                            i += 2;
                            continue;
                        }
                        if (ch == '"')
                        {
                            inString = false;
                        }
                        i++;
                        continue;
                    }

                    if (ch == '"')
                    {
                        inString = true;
                    }
                    else if (ch == '{' || ch == '[')
                    {
                        depth++;
                    }
                    else if (ch == '}' || ch == ']')
                    {
                        depth--;
                        if (depth == 0)
                        {
                            return i + 1;
                        }
                    }
                    i++;
                }
                return -1;
            }

            int p = pos;
            while (p < json.Length)
            {
                char ch = json[p];
                if (ch == ',' || ch == '}' || ch == ']' || char.IsWhiteSpace(ch))
                {
                    return p;
                }
                p++;
            }
            return p;
        }

        private static bool TryFindObjectPropertyValueSpan(
            string json,
            int objBracePos,
            string targetKey,
            out int valStart,
            out int valEnd)
        {
            valStart = -1;
            valEnd = -1;
            if (objBracePos < 0 || objBracePos >= json.Length || json[objBracePos] != '{')
            {
                return false;
            }

            int pos = SkipWhitespace(json, objBracePos + 1);
            if (pos >= json.Length || json[pos] == '}')
            {
                return false;
            }

            while (pos < json.Length)
            {
                int keyEnd;
                string keyText;
                if (!ReadJsonStringToken(json, pos, out keyEnd, out keyText))
                {
                    return false;
                }

                pos = SkipWhitespace(json, keyEnd);
                if (pos >= json.Length || json[pos] != ':')
                {
                    return false;
                }

                int curValStart = SkipWhitespace(json, pos + 1);
                int curValEnd = FindValueEnd(json, curValStart);
                if (curValEnd < 0)
                {
                    return false;
                }

                if (string.Equals(keyText, targetKey, StringComparison.Ordinal))
                {
                    valStart = curValStart;
                    valEnd = curValEnd;
                    return true;
                }

                pos = SkipWhitespace(json, curValEnd);
                if (pos >= json.Length)
                {
                    return false;
                }
                if (json[pos] == ',')
                {
                    pos = SkipWhitespace(json, pos + 1);
                    continue;
                }
                break;
            }
            return false;
        }

        private static string ApplyEdits(string source, List<JsonPatchEdit> edits)
        {
            edits.Sort(delegate(JsonPatchEdit a, JsonPatchEdit b)
            {
                return b.Start.CompareTo(a.Start);
            });

            StringBuilder sb = new StringBuilder(source);
            for (int i = 0; i < edits.Count; i++)
            {
                JsonPatchEdit e = edits[i];
                sb.Remove(e.Start, e.End - e.Start);
                sb.Insert(e.Start, e.Replacement);
            }
            return sb.ToString();
        }

        public static bool HealProfilePreferencesJson(string json, out string updatedJson)
        {
            updatedJson = json;
            if (string.IsNullOrEmpty(json))
            {
                return false;
            }

            int rootPos = SkipWhitespace(json, 0);
            int profStart, profEnd;
            if (!TryFindObjectPropertyValueSpan(json, rootPos, "profile", out profStart, out profEnd))
            {
                return false;
            }
            if (profStart >= json.Length || json[profStart] != '{')
            {
                return false;
            }

            List<JsonPatchEdit> edits = new List<JsonPatchEdit>();

            int exitStart, exitEnd;
            if (TryFindObjectPropertyValueSpan(json, profStart, "exit_type", out exitStart, out exitEnd))
            {
                string rawVal = json.Substring(exitStart, exitEnd - exitStart);
                if (string.Equals(rawVal, "\"Crashed\"", StringComparison.Ordinal))
                {
                    edits.Add(new JsonPatchEdit { Start = exitStart, End = exitEnd, Replacement = "\"Normal\"" });
                }
            }

            int cleanStart, cleanEnd;
            if (TryFindObjectPropertyValueSpan(json, profStart, "exited_cleanly", out cleanStart, out cleanEnd))
            {
                string rawVal = json.Substring(cleanStart, cleanEnd - cleanStart);
                if (string.Equals(rawVal, "false", StringComparison.Ordinal))
                {
                    edits.Add(new JsonPatchEdit { Start = cleanStart, End = cleanEnd, Replacement = "true" });
                }
            }

            if (edits.Count == 0)
            {
                return false;
            }

            updatedJson = ApplyEdits(json, edits);
            return true;
        }

        public static bool HealLocalStateJson(string json, out string updatedJson)
        {
            updatedJson = json;
            if (string.IsNullOrEmpty(json))
            {
                return false;
            }

            int rootPos = SkipWhitespace(json, 0);
            int metricsStart, metricsEnd;
            if (!TryFindObjectPropertyValueSpan(json, rootPos, "user_experience_metrics", out metricsStart, out metricsEnd))
            {
                return false;
            }
            if (metricsStart >= json.Length || json[metricsStart] != '{')
            {
                return false;
            }

            int stabilityStart, stabilityEnd;
            if (!TryFindObjectPropertyValueSpan(json, metricsStart, "stability", out stabilityStart, out stabilityEnd))
            {
                return false;
            }
            if (stabilityStart >= json.Length || json[stabilityStart] != '{')
            {
                return false;
            }

            int cleanStart, cleanEnd;
            if (!TryFindObjectPropertyValueSpan(json, stabilityStart, "exited_cleanly", out cleanStart, out cleanEnd))
            {
                return false;
            }

            string rawVal = json.Substring(cleanStart, cleanEnd - cleanStart);
            if (!string.Equals(rawVal, "false", StringComparison.Ordinal))
            {
                return false;
            }

            List<JsonPatchEdit> edits = new List<JsonPatchEdit>();
            edits.Add(new JsonPatchEdit { Start = cleanStart, End = cleanEnd, Replacement = "true" });
            updatedJson = ApplyEdits(json, edits);
            return true;
        }

        private static bool TryAtomicPatchFile(string filePath, bool isLocalState, Logger logger)
        {
            if (!File.Exists(filePath))
            {
                return false;
            }

            try
            {
                FileAttributes attrs = File.GetAttributes(filePath);
                if ((attrs & FileAttributes.ReadOnly) != 0)
                {
                    if (logger != null)
                    {
                        logger.Warn("HEAL skipped read-only Chrome state file: " + filePath);
                    }
                    return false;
                }

                UTF8Encoding utf8NoBom = new UTF8Encoding(false);
                string content = File.ReadAllText(filePath, utf8NoBom);
                string patched;
                bool changed = isLocalState
                    ? HealLocalStateJson(content, out patched)
                    : HealProfilePreferencesJson(content, out patched);

                if (!changed)
                {
                    return false;
                }

                string tmpPath = filePath + ".killchrome.tmp";
                try
                {
                    File.WriteAllText(tmpPath, patched, utf8NoBom);
                    File.Replace(tmpPath, filePath, null, true);
                    return true;
                }
                finally
                {
                    if (File.Exists(tmpPath))
                    {
                        try
                        {
                            File.Delete(tmpPath);
                        }
                        catch
                        {
                        }
                    }
                }
            }
            catch (Exception ex)
            {
                if (logger != null)
                {
                    logger.Warn(string.Format("HEAL failed for {0}: {1}", filePath, ex.Message));
                }
                return false;
            }
        }

        public static int HealUserDataCleanExit(string userDataDir, Logger logger)
        {
            string normDir = NormalizeDirPath(userDataDir);
            if (string.IsNullOrEmpty(normDir) || !Directory.Exists(normDir))
            {
                return 0;
            }

            int patchedCount = 0;
            try
            {
                string[] subDirs = Directory.GetDirectories(normDir);
                for (int i = 0; i < subDirs.Length; i++)
                {
                    string prefs = Path.Combine(subDirs[i], "Preferences");
                    if (TryAtomicPatchFile(prefs, false, logger))
                    {
                        patchedCount++;
                    }
                }
            }
            catch (Exception ex)
            {
                if (logger != null)
                {
                    logger.Warn("HEAL profile scan error: " + ex.Message);
                }
            }

            string localState = Path.Combine(normDir, "Local State");
            if (TryAtomicPatchFile(localState, true, logger))
            {
                patchedCount++;
            }

            if (patchedCount > 0 && logger != null)
            {
                logger.Info(string.Format("HEAL clean_exit user_data={0} patched_files={1}", normDir, patchedCount));
            }
            return patchedCount;
        }
    }
}

