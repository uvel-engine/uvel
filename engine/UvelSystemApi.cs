using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Xml;

namespace Uvel.WPF
{
    /// <summary>
    /// Uvel System &amp; File Intelligence API for Generative OS / Personal Ephemeral Software.
    /// Provides instant access to OS special folders (Downloads, Desktop, Pictures, Documents),
    /// directory scanning, newest-file detection, Recycle Bin deletion, and structured CSV/TSV/JSON parsing.
    /// </summary>
    public static class UvelSystemApi
    {
        private static readonly Guid KnownFolderDownloads = new Guid("374DE290-123F-4565-9164-39C4925E467B");

        [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
        private static extern int SHGetKnownFolderPath([MarshalAs(UnmanagedType.LPStruct)] Guid rfid, uint dwFlags, IntPtr hToken, out IntPtr ppszPath);

        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Auto)]
        private struct SHFILEOPSTRUCT
        {
            public IntPtr hwnd;
            [MarshalAs(UnmanagedType.U4)]
            public int wFunc;
            public string pFrom;
            public string pTo;
            public ushort fFlags;
            [MarshalAs(UnmanagedType.Bool)]
            public bool fAnyOperationsAborted;
            public IntPtr hNameMappings;
            public string lpszProgressTitle;
        }

        [DllImport("shell32.dll", CharSet = CharSet.Auto)]
        private static extern int SHFileOperation(ref SHFILEOPSTRUCT FileOp);

        private const int FO_DELETE = 0x0003;
        private const ushort FOF_ALLOWUNDO = 0x0040;
        private const ushort FOF_NOCONFIRMATION = 0x0010;
        private const ushort FOF_SILENT = 0x0004;
        private const ushort FOF_NOERRORUI = 0x0400;

        #region Special Folders & Path Resolution

        public static string GetSpecialFolder(string name)
        {
            if (string.IsNullOrEmpty(name)) return Environment.CurrentDirectory;
            string key = name.Trim().ToLowerInvariant();

            switch (key)
            {
                case "downloads":
                case "download":
                    return GetDownloadsPath();
                case "desktop":
                    return Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory);
                case "documents":
                case "mydocuments":
                case "docs":
                    return Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments);
                case "pictures":
                case "mypictures":
                case "photos":
                    return Environment.GetFolderPath(Environment.SpecialFolder.MyPictures);
                case "music":
                case "mymusic":
                    return Environment.GetFolderPath(Environment.SpecialFolder.MyMusic);
                case "videos":
                case "myvideos":
                    return Environment.GetFolderPath(Environment.SpecialFolder.MyVideos);
                case "home":
                case "user":
                case "userprofile":
                    return Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
                case "appdata":
                case "roaming":
                    return Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData);
                case "localappdata":
                case "local":
                    return Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
                case "temp":
                case "tmp":
                    return Path.GetTempPath().TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
                case "cwd":
                case "current":
                    return Environment.CurrentDirectory;
                default:
                    return ExpandPath(name);
            }
        }

        public static string GetDownloadsPath()
        {
            IntPtr outPath = IntPtr.Zero;
            try
            {
                int hr = SHGetKnownFolderPath(KnownFolderDownloads, 0, IntPtr.Zero, out outPath);
                if (hr >= 0 && outPath != IntPtr.Zero)
                {
                    string result = Marshal.PtrToStringUni(outPath);
                    if (!string.IsNullOrEmpty(result) && Directory.Exists(result))
                        return result;
                }
            }
            catch { }
            finally
            {
                if (outPath != IntPtr.Zero)
                    Marshal.FreeCoTaskMem(outPath);
            }

            string profile = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
            if (!string.IsNullOrEmpty(profile))
            {
                string fallback = Path.Combine(profile, "Downloads");
                if (Directory.Exists(fallback)) return fallback;
            }
            return Environment.CurrentDirectory;
        }

        public static string ExpandPath(string rawPath, string baseXmlPath = null)
        {
            if (string.IsNullOrEmpty(rawPath)) return "";
            string p = Environment.ExpandEnvironmentVariables(rawPath.Trim());

            if (p.StartsWith("$", StringComparison.Ordinal))
            {
                int slash = p.IndexOfAny(new char[] { '/', '\\' });
                if (slash < 0)
                {
                    return GetSpecialFolder(p.Substring(1));
                }
                else
                {
                    string special = GetSpecialFolder(p.Substring(1, slash - 1));
                    string rest = p.Substring(slash + 1).Replace('/', Path.DirectorySeparatorChar).Replace('\\', Path.DirectorySeparatorChar);
                    return Path.Combine(special, rest);
                }
            }

            if (p.StartsWith("~/", StringComparison.Ordinal) || p.StartsWith("~\\", StringComparison.Ordinal))
            {
                string home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
                return Path.Combine(home, p.Substring(2));
            }
            if (p == "~")
            {
                return Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
            }

            // Recognize bare special folder tokens like "Downloads" or "Pictures" when not a local relative dir
            string lower = p.ToLowerInvariant();
            if ((lower == "downloads" || lower == "desktop" || lower == "documents" || lower == "pictures" || lower == "videos" || lower == "music" || lower == "temp") &&
                !Directory.Exists(p) && !File.Exists(p))
            {
                return GetSpecialFolder(lower);
            }

            if (!Path.IsPathRooted(p) && !string.IsNullOrEmpty(baseXmlPath))
            {
                try
                {
                    string baseDir = Path.GetDirectoryName(baseXmlPath);
                    if (!string.IsNullOrEmpty(baseDir))
                    {
                        string candidate = Path.GetFullPath(Path.Combine(baseDir, p));
                        if (File.Exists(candidate) || Directory.Exists(candidate))
                            return candidate;
                    }
                }
                catch { }
            }

            return p;
        }

        #endregion

        #region Directory Scanning & Latest File Discovery

        public class UvelFileRecord
        {
            public string FullPath { get; set; }
            public string Name { get; set; }
            public string Extension { get; set; }
            public long SizeBytes { get; set; }
            public string SizeHuman { get; set; }
            public DateTime Modified { get; set; }
            public DateTime Created { get; set; }
            public string Kind { get; set; }

            public string ModifiedHuman
            {
                get { return Modified.ToString("yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture); }
            }

            public string DirectoryPath
            {
                get { return !string.IsNullOrEmpty(FullPath) ? (Path.GetDirectoryName(FullPath) ?? "") : ""; }
            }
        }

        public class UvelFileEntry : UvelFileRecord
        {
        }

        public class UvelFileInspection
        {
            public bool Exists { get; set; }
            public string FullPath { get; set; }
            public string Name { get; set; }
            public string Extension { get; set; }
            public string Kind { get; set; }
            public long SizeBytes { get; set; }
            public string SizeHuman { get; set; }
            public string ModifiedHuman { get; set; }
            public int RowCount { get; set; }
            public int ColumnCount { get; set; }
            public string TextPreview { get; set; }
        }

        public static List<UvelFileRecord> ScanDirectory(string folderPath, string extensionsFilter, bool recursive, string sortBy, int limit, string baseXmlPath = null)
        {
            string s = (sortBy ?? "newest").Trim().ToLowerInvariant();
            bool desc = s != "oldest" && s != "name" && s != "name_asc" && s != "size_asc";
            string normalizedSort = (s == "newest" || s == "oldest") ? "modified" : s.Replace("_desc", "").Replace("_asc", "");
            string resolvedFolder = ExpandPath(folderPath, baseXmlPath);
            return ScanDirectory(resolvedFolder, extensionsFilter, normalizedSort, desc, limit, recursive);
        }

        public static List<UvelFileRecord> ScanDirectory(string folderPath, string extensionsFilter, string sortBy, bool descending, int limit, bool recursive)
        {
            List<UvelFileRecord> records = new List<UvelFileRecord>();
            string resolved = ExpandPath(folderPath);
            if (string.IsNullOrEmpty(resolved) || !Directory.Exists(resolved))
                return records;

            HashSet<string> allowedExts = ParseExtensionsFilter(extensionsFilter);
            SearchOption opt = recursive ? SearchOption.AllDirectories : SearchOption.TopDirectoryOnly;

            IEnumerable<string> files;
            try
            {
                files = Directory.EnumerateFiles(resolved, "*", opt);
            }
            catch
            {
                return records;
            }

            foreach (string file in files)
            {
                try
                {
                    string ext = Path.GetExtension(file) ?? "";
                    if (allowedExts != null && allowedExts.Count > 0 && !allowedExts.Contains(ext.ToLowerInvariant()))
                        continue;

                    // Skip temporary partial browser downloads
                    string lowerExt = ext.ToLowerInvariant();
                    if (lowerExt == ".crdownload" || lowerExt == ".part" || lowerExt == ".tmp")
                        continue;

                    FileInfo fi = new FileInfo(file);
                    if ((fi.Attributes & FileAttributes.Hidden) != 0 || (fi.Attributes & FileAttributes.System) != 0)
                        continue;

                    records.Add(CreateRecord(fi));
                }
                catch { }
            }

            string sort = (sortBy ?? "modified").Trim().ToLowerInvariant();
            records.Sort(delegate(UvelFileRecord a, UvelFileRecord b)
            {
                int cmp;
                switch (sort)
                {
                    case "name":
                        cmp = string.Compare(a.Name, b.Name, StringComparison.OrdinalIgnoreCase);
                        break;
                    case "size":
                        cmp = a.SizeBytes.CompareTo(b.SizeBytes);
                        break;
                    case "created":
                        cmp = a.Created.CompareTo(b.Created);
                        break;
                    case "type":
                    case "ext":
                    case "extension":
                        cmp = string.Compare(a.Extension, b.Extension, StringComparison.OrdinalIgnoreCase);
                        break;
                    default:
                        cmp = a.Modified.CompareTo(b.Modified);
                        break;
                }
                return descending ? -cmp : cmp;
            });

            if (limit > 0 && records.Count > limit)
            {
                records.RemoveRange(limit, records.Count - limit);
            }

            return records;
        }

        public static UvelFileRecord GetLatestFile(string folderPath, string extensionsFilter)
        {
            List<UvelFileRecord> list = ScanDirectory(folderPath, extensionsFilter, "modified", true, 1, false);
            return list.Count > 0 ? list[0] : null;
        }

        public static UvelFileRecord GetLatestFile(string folderPath, string extensionsFilter, bool recursive, string baseXmlPath)
        {
            string resolved = ExpandPath(folderPath, baseXmlPath);
            List<UvelFileRecord> list = ScanDirectory(resolved, extensionsFilter, "modified", true, 1, recursive);
            return list.Count > 0 ? list[0] : null;
        }

        public static UvelFileRecord InspectFile(string filePath, string baseXmlPath = null)
        {
            string resolved = ExpandPath(filePath, baseXmlPath);
            if (string.IsNullOrEmpty(resolved) || !File.Exists(resolved)) return null;
            try
            {
                return CreateRecord(new FileInfo(resolved));
            }
            catch
            {
                return null;
            }
        }

        public static UvelFileInspection InspectFile(string filePath, int maxRows, string baseXmlPath)
        {
            UvelFileRecord rec = InspectFile(filePath, baseXmlPath);
            if (rec == null)
            {
                return new UvelFileInspection { Exists = false, Kind = "unknown", SizeHuman = "0 B" };
            }

            UvelFileInspection info = new UvelFileInspection
            {
                Exists = true,
                FullPath = rec.FullPath,
                Name = rec.Name,
                Extension = rec.Extension,
                Kind = rec.Kind,
                SizeBytes = rec.SizeBytes,
                SizeHuman = rec.SizeHuman,
                ModifiedHuman = rec.ModifiedHuman,
                TextPreview = ""
            };

            if (rec.Kind == "table" || rec.Kind == "json")
            {
                UvelTableData td = ParseTableFromFile(rec.FullPath, maxRows > 0 ? maxRows : 500);
                info.RowCount = td.Rows.Count;
                info.ColumnCount = td.Columns.Count;
                info.TextPreview = ReadTextPreview(rec.FullPath, 16384);
            }
            else if (rec.Kind == "text" || rec.Kind == "markdown" || rec.Kind == "web")
            {
                info.TextPreview = ReadTextPreview(rec.FullPath, 32768);
            }

            return info;
        }

        private static UvelFileRecord CreateRecord(FileInfo fi)
        {
            string ext = (fi.Extension ?? "").ToLowerInvariant();
            return new UvelFileRecord
            {
                FullPath = fi.FullName,
                Name = fi.Name,
                Extension = ext,
                SizeBytes = fi.Length,
                SizeHuman = FormatBytes(fi.Length),
                Modified = fi.LastWriteTime,
                Created = fi.CreationTime,
                Kind = ClassifyExtension(ext)
            };
        }

        public static string ClassifyExtension(string ext)
        {
            if (string.IsNullOrEmpty(ext)) return "binary";
            string e = ext.ToLowerInvariant();
            if (!e.StartsWith(".")) e = "." + e;

            switch (e)
            {
                case ".csv":
                case ".tsv":
                    return "table";
                case ".json":
                case ".jsonl":
                case ".ndjson":
                    return "json";
                case ".jpg":
                case ".jpeg":
                case ".png":
                case ".gif":
                case ".bmp":
                case ".webp":
                case ".ico":
                case ".tiff":
                    return "image";
                case ".html":
                case ".htm":
                case ".svg":
                case ".pdf":
                    return "web";
                case ".md":
                case ".markdown":
                    return "markdown";
                case ".txt":
                case ".log":
                case ".ini":
                case ".cfg":
                case ".conf":
                case ".env":
                case ".yaml":
                case ".yml":
                case ".toml":
                case ".xml":
                case ".xaml":
                case ".cs":
                case ".js":
                case ".ts":
                case ".py":
                case ".sql":
                case ".bat":
                case ".ps1":
                case ".sh":
                    return "text";
                case ".zip":
                case ".rar":
                case ".7z":
                case ".tar":
                case ".gz":
                    return "archive";
                case ".mp3":
                case ".wav":
                case ".ogg":
                case ".flac":
                case ".m4a":
                    return "audio";
                case ".mp4":
                case ".mkv":
                case ".webm":
                case ".avi":
                case ".mov":
                    return "video";
                default:
                    return "binary";
            }
        }

        private static HashSet<string> ParseExtensionsFilter(string filter)
        {
            if (string.IsNullOrWhiteSpace(filter) || filter.Trim() == "*" || filter.Trim() == "*.*")
                return null;

            string preset = filter.Trim().ToLowerInvariant();
            if (preset == "images" || preset == "image" || preset == "photos")
                filter = ".jpg,.jpeg,.png,.gif,.bmp,.webp,.ico,.tiff";
            else if (preset == "tables" || preset == "data")
                filter = ".csv,.tsv,.json,.jsonl";
            else if (preset == "documents" || preset == "docs")
                filter = ".pdf,.txt,.md,.csv,.json,.xml,.html,.docx,.xlsx";

            HashSet<string> set = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            string[] parts = filter.Split(new char[] { ',', ';', '|', ' ' }, StringSplitOptions.RemoveEmptyEntries);
            foreach (string raw in parts)
            {
                string clean = raw.Trim().TrimStart('*');
                if (string.IsNullOrEmpty(clean) || clean == ".") continue;
                if (!clean.StartsWith(".")) clean = "." + clean;
                set.Add(clean.ToLowerInvariant());
            }
            return set.Count > 0 ? set : null;
        }

        public static string FormatBytes(long bytes)
        {
            if (bytes < 1024) return bytes.ToString(CultureInfo.InvariantCulture) + " B";
            if (bytes < 1024 * 1024) return (bytes / 1024.0).ToString("F1", CultureInfo.InvariantCulture) + " KB";
            if (bytes < 1024L * 1024L * 1024L) return (bytes / (1024.0 * 1024.0)).ToString("F1", CultureInfo.InvariantCulture) + " MB";
            return (bytes / (1024.0 * 1024.0 * 1024.0)).ToString("F2", CultureInfo.InvariantCulture) + " GB";
        }

        public static string SerializeFileListToJson(List<UvelFileRecord> records)
        {
            StringBuilder sb = new StringBuilder();
            sb.Append("[");
            for (int i = 0; i < records.Count; i++)
            {
                if (i > 0) sb.Append(",");
                UvelFileRecord r = records[i];
                sb.Append("{");
                sb.Append("\"name\":\"").Append(EscapeJson(r.Name)).Append("\",");
                sb.Append("\"ext\":\"").Append(EscapeJson(r.Extension)).Append("\",");
                sb.Append("\"kind\":\"").Append(EscapeJson(r.Kind)).Append("\",");
                sb.Append("\"size\":\"").Append(EscapeJson(r.SizeHuman)).Append("\",");
                sb.Append("\"bytes\":").Append(r.SizeBytes.ToString(CultureInfo.InvariantCulture)).Append(",");
                sb.Append("\"modified\":\"").Append(r.Modified.ToString("yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture)).Append("\",");
                sb.Append("\"path\":\"").Append(EscapeJson(r.FullPath)).Append("\"");
                sb.Append("}");
            }
            sb.Append("]");
            return sb.ToString();
        }

        public static string FileEntriesToJson(List<UvelFileRecord> records)
        {
            return SerializeFileListToJson(records);
        }

        #endregion

        #region Safe Deletion (Recycle Bin) & Shell Operations

        public static bool DeleteFile(string path, bool sendToRecycleBin, string baseXmlPath = null)
        {
            string resolved = ExpandPath(path, baseXmlPath);
            if (string.IsNullOrEmpty(resolved) || !File.Exists(resolved))
                return false;

            if (sendToRecycleBin)
            {
                try
                {
                    SHFILEOPSTRUCT fs = new SHFILEOPSTRUCT();
                    fs.wFunc = FO_DELETE;
                    fs.pFrom = resolved + '\0' + '\0';
                    fs.fFlags = (ushort)(FOF_ALLOWUNDO | FOF_NOCONFIRMATION | FOF_SILENT | FOF_NOERRORUI);
                    int ret = SHFileOperation(ref fs);
                    if (ret == 0 && !File.Exists(resolved))
                        return true;
                }
                catch { }
            }

            try
            {
                File.Delete(resolved);
                return true;
            }
            catch
            {
                return false;
            }
        }

        public static bool RevealInExplorer(string path, string baseXmlPath = null)
        {
            string resolved = ExpandPath(path, baseXmlPath);
            if (string.IsNullOrEmpty(resolved)) return false;

            try
            {
                if (File.Exists(resolved))
                {
                    Process.Start(new ProcessStartInfo("explorer.exe", "/select,\"" + resolved + "\"") { UseShellExecute = true });
                    return true;
                }
                if (Directory.Exists(resolved))
                {
                    Process.Start(new ProcessStartInfo("explorer.exe", "\"" + resolved + "\"") { UseShellExecute = true });
                    return true;
                }
            }
            catch { }
            return false;
        }

        public static bool OpenWithDefaultApp(string pathOrUrl, string baseXmlPath = null)
        {
            if (string.IsNullOrEmpty(pathOrUrl)) return false;
            string target = pathOrUrl.StartsWith("http://", StringComparison.OrdinalIgnoreCase) ||
                            pathOrUrl.StartsWith("https://", StringComparison.OrdinalIgnoreCase)
                ? pathOrUrl
                : ExpandPath(pathOrUrl, baseXmlPath);
            try
            {
                Process.Start(new ProcessStartInfo(target) { UseShellExecute = true });
                return true;
            }
            catch
            {
                return false;
            }
        }

        #endregion

        #region Structured Table Parsing (CSV / TSV / JSON / JSONL)

        public class UvelTableData
        {
            public List<string> Columns { get; set; }
            public List<Dictionary<string, string>> Rows { get; set; }

            public UvelTableData()
            {
                Columns = new List<string>();
                Rows = new List<Dictionary<string, string>>();
            }
        }

        public static UvelTableData ParseTableFromFile(string filePath, int maxRows = 5000)
        {
            string resolved = ExpandPath(filePath);
            if (string.IsNullOrEmpty(resolved) || !File.Exists(resolved))
                return new UvelTableData();

            string ext = (Path.GetExtension(resolved) ?? "").ToLowerInvariant();
            string content = ReadTextPreview(resolved, 8 * 1024 * 1024);

            if (ext == ".json")
                return ParseJsonTable(content, maxRows);
            if (ext == ".jsonl" || ext == ".ndjson")
                return ParseJsonLinesTable(content, maxRows);
            if (ext == ".tsv")
                return ParseDelimitedTable(content, '\t', maxRows);
            if (ext == ".csv")
            {
                char sep = DetectCsvDelimiter(content);
                return ParseDelimitedTable(content, sep, maxRows);
            }

            // Auto-detect from content
            string trimmed = content.TrimStart();
            if (trimmed.StartsWith("[") || trimmed.StartsWith("{"))
                return ParseJsonTable(content, maxRows);

            return ParseDelimitedTable(content, DetectCsvDelimiter(content), maxRows);
        }

        public static UvelTableData ParseTableFromText(string raw, int maxRows = 5000)
        {
            if (string.IsNullOrWhiteSpace(raw))
                return new UvelTableData();

            string trimmed = raw.TrimStart();
            if (trimmed.StartsWith("[") || trimmed.StartsWith("{"))
                return ParseJsonTable(raw, maxRows);

            return ParseDelimitedTable(raw, DetectCsvDelimiter(raw), maxRows);
        }

        public static string ReadTextPreview(string path, int maxBytes = 262144)
        {
            string resolved = ExpandPath(path);
            if (string.IsNullOrEmpty(resolved) || !File.Exists(resolved)) return "";
            try
            {
                using (FileStream fs = new FileStream(resolved, FileMode.Open, FileAccess.Read, FileShare.ReadWrite))
                {
                    int toRead = (int)Math.Min(fs.Length, maxBytes);
                    byte[] buffer = new byte[toRead];
                    int read = fs.Read(buffer, 0, toRead);
                    string text = Encoding.UTF8.GetString(buffer, 0, read);
                    if (text.Length > 0 && text[0] == '\uFEFF')
                        text = text.Substring(1);
                    return text;
                }
            }
            catch
            {
                return "";
            }
        }

        public static char DetectCsvDelimiter(string sample)
        {
            if (string.IsNullOrEmpty(sample)) return ',';
            int endLine = sample.IndexOf('\n');
            string firstLine = endLine >= 0 ? sample.Substring(0, endLine) : sample;

            int commas = CountOutsideQuotes(firstLine, ',');
            int semis = CountOutsideQuotes(firstLine, ';');
            int tabs = CountOutsideQuotes(firstLine, '\t');
            int pipes = CountOutsideQuotes(firstLine, '|');

            if (tabs >= commas && tabs >= semis && tabs > 0) return '\t';
            if (semis > commas && semis >= pipes) return ';';
            if (pipes > commas && pipes > semis) return '|';
            return ',';
        }

        private static int CountOutsideQuotes(string line, char target)
        {
            bool inQuotes = false;
            int count = 0;
            for (int i = 0; i < line.Length; i++)
            {
                char c = line[i];
                if (c == '"') inQuotes = !inQuotes;
                else if (!inQuotes && c == target) count++;
            }
            return count;
        }

        public static UvelTableData ParseDelimitedTable(string content, char delimiter, int maxRows)
        {
            UvelTableData table = new UvelTableData();
            if (string.IsNullOrEmpty(content)) return table;

            List<List<string>> rawRows = ParseDelimitedRows(content, delimiter, maxRows + 1);
            if (rawRows.Count == 0) return table;

            List<string> header = rawRows[0];
            HashSet<string> usedCols = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

            for (int c = 0; c < header.Count; c++)
            {
                string colName = (header[c] ?? "").Trim();
                if (string.IsNullOrEmpty(colName)) colName = "Column_" + (c + 1);
                string unique = colName;
                int suffix = 2;
                while (usedCols.Contains(unique))
                {
                    unique = colName + "_" + suffix;
                    suffix++;
                }
                usedCols.Add(unique);
                table.Columns.Add(unique);
            }

            for (int r = 1; r < rawRows.Count; r++)
            {
                List<string> vals = rawRows[r];
                if (vals.Count == 1 && string.IsNullOrWhiteSpace(vals[0])) continue;

                Dictionary<string, string> rowDict = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
                for (int c = 0; c < table.Columns.Count; c++)
                {
                    rowDict[table.Columns[c]] = c < vals.Count ? vals[c] : "";
                }
                table.Rows.Add(rowDict);
            }

            return table;
        }

        private static List<List<string>> ParseDelimitedRows(string text, char delimiter, int maxRows)
        {
            List<List<string>> rows = new List<List<string>>();
            List<string> currentRow = new List<string>();
            StringBuilder field = new StringBuilder();
            bool inQuotes = false;

            for (int i = 0; i < text.Length; i++)
            {
                char c = text[i];
                if (inQuotes)
                {
                    if (c == '"')
                    {
                        if (i + 1 < text.Length && text[i + 1] == '"')
                        {
                            field.Append('"');
                            i++;
                        }
                        else
                        {
                            inQuotes = false;
                        }
                    }
                    else
                    {
                        field.Append(c);
                    }
                }
                else
                {
                    if (c == '"')
                    {
                        inQuotes = true;
                    }
                    else if (c == delimiter)
                    {
                        currentRow.Add(field.ToString());
                        field.Length = 0;
                    }
                    else if (c == '\r' || c == '\n')
                    {
                        if (c == '\r' && i + 1 < text.Length && text[i + 1] == '\n') i++;
                        currentRow.Add(field.ToString());
                        field.Length = 0;
                        rows.Add(currentRow);
                        if (rows.Count >= maxRows) return rows;
                        currentRow = new List<string>();
                    }
                    else
                    {
                        field.Append(c);
                    }
                }
            }

            if (field.Length > 0 || currentRow.Count > 0)
            {
                currentRow.Add(field.ToString());
                rows.Add(currentRow);
            }

            return rows;
        }

        public static UvelTableData ParseJsonLinesTable(string content, int maxRows)
        {
            UvelTableData table = new UvelTableData();
            if (string.IsNullOrWhiteSpace(content)) return table;

            HashSet<string> colSet = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            string[] lines = content.Split(new char[] { '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries);
            foreach (string line in lines)
            {
                if (table.Rows.Count >= maxRows) break;
                string trimmed = line.Trim();
                if (!trimmed.StartsWith("{")) continue;

                Dictionary<string, string> obj = ParseFlatJsonObject(trimmed);
                if (obj.Count == 0) continue;
                foreach (string k in obj.Keys)
                {
                    if (!colSet.Contains(k))
                    {
                        colSet.Add(k);
                        table.Columns.Add(k);
                    }
                }
                table.Rows.Add(obj);
            }
            return table;
        }

        public static UvelTableData ParseJsonTable(string json, int maxRows)
        {
            UvelTableData table = new UvelTableData();
            if (string.IsNullOrWhiteSpace(json)) return table;

            string trimmed = json.Trim();

            // If root is an object, check if it wraps an array property (e.g., {"items":[...]} or {"data":[...]})
            if (trimmed.StartsWith("{"))
            {
                string innerArray = ExtractFirstJsonArrayFromObject(trimmed);
                if (!string.IsNullOrEmpty(innerArray))
                {
                    trimmed = innerArray;
                }
                else
                {
                    // Single object -> Key / Value table
                    table.Columns.Add("Property");
                    table.Columns.Add("Value");
                    Dictionary<string, string> kv = ParseFlatJsonObject(trimmed);
                    foreach (KeyValuePair<string, string> pair in kv)
                    {
                        Dictionary<string, string> row = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
                        row["Property"] = pair.Key;
                        row["Value"] = pair.Value;
                        table.Rows.Add(row);
                    }
                    return table;
                }
            }

            if (!trimmed.StartsWith("[")) return table;

            List<string> elements = SplitJsonArrayElements(trimmed);
            HashSet<string> colSet = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

            for (int i = 0; i < elements.Count && table.Rows.Count < maxRows; i++)
            {
                string el = elements[i].Trim();
                if (el.StartsWith("{"))
                {
                    Dictionary<string, string> obj = ParseFlatJsonObject(el);
                    foreach (string k in obj.Keys)
                    {
                        if (!colSet.Contains(k))
                        {
                            colSet.Add(k);
                            table.Columns.Add(k);
                        }
                    }
                    table.Rows.Add(obj);
                }
                else
                {
                    if (!colSet.Contains("Value"))
                    {
                        colSet.Add("Value");
                        table.Columns.Add("Value");
                    }
                    Dictionary<string, string> row = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
                    row["Value"] = UnquoteJsonScalar(el);
                    table.Rows.Add(row);
                }
            }

            return table;
        }

        private static string ExtractFirstJsonArrayFromObject(string objJson)
        {
            bool inStr = false;
            int depth = 0;
            for (int i = 0; i < objJson.Length; i++)
            {
                char c = objJson[i];
                if (c == '"' && (i == 0 || objJson[i - 1] != '\\')) inStr = !inStr;
                if (inStr) continue;
                if (c == '{') depth++;
                else if (c == '}') depth--;
                else if (c == '[' && depth == 1)
                {
                    int arrDepth = 0;
                    bool arrStr = false;
                    for (int j = i; j < objJson.Length; j++)
                    {
                        char ac = objJson[j];
                        if (ac == '"' && (j == 0 || objJson[j - 1] != '\\')) arrStr = !arrStr;
                        if (arrStr) continue;
                        if (ac == '[') arrDepth++;
                        else if (ac == ']')
                        {
                            arrDepth--;
                            if (arrDepth == 0) return objJson.Substring(i, j - i + 1);
                        }
                    }
                }
            }
            return null;
        }

        public static List<string> SplitJsonArrayElements(string arrayJson)
        {
            List<string> list = new List<string>();
            if (string.IsNullOrWhiteSpace(arrayJson)) return list;

            int start = arrayJson.IndexOf('[');
            int end = arrayJson.LastIndexOf(']');
            if (start < 0 || end <= start) return list;

            int depth = 0;
            bool inStr = false;
            int itemStart = start + 1;

            for (int i = start + 1; i < end; i++)
            {
                char c = arrayJson[i];
                if (c == '"' && (i == 0 || arrayJson[i - 1] != '\\')) inStr = !inStr;
                if (inStr) continue;

                if (c == '{' || c == '[') depth++;
                else if (c == '}' || c == ']') depth--;
                else if (c == ',' && depth == 0)
                {
                    string chunk = arrayJson.Substring(itemStart, i - itemStart).Trim();
                    if (!string.IsNullOrEmpty(chunk)) list.Add(chunk);
                    itemStart = i + 1;
                }
            }

            string last = arrayJson.Substring(itemStart, end - itemStart).Trim();
            if (!string.IsNullOrEmpty(last)) list.Add(last);
            return list;
        }

        public static Dictionary<string, string> ParseFlatJsonObject(string objJson)
        {
            Dictionary<string, string> dict = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            if (string.IsNullOrWhiteSpace(objJson)) return dict;

            int start = objJson.IndexOf('{');
            int end = objJson.LastIndexOf('}');
            if (start < 0 || end <= start) return dict;

            int i = start + 1;
            while (i < end)
            {
                while (i < end && (char.IsWhiteSpace(objJson[i]) || objJson[i] == ',')) i++;
                if (i >= end || objJson[i] != '"') break;

                string key = ReadJsonString(objJson, ref i);
                while (i < end && char.IsWhiteSpace(objJson[i])) i++;
                if (i >= end || objJson[i] != ':') break;
                i++; // skip ':'
                while (i < end && char.IsWhiteSpace(objJson[i])) i++;
                if (i >= end) break;

                string val;
                char vc = objJson[i];
                if (vc == '"')
                {
                    val = ReadJsonString(objJson, ref i);
                }
                else if (vc == '{' || vc == '[')
                {
                    int valStart = i;
                    int depth = 0;
                    bool inStr = false;
                    for (; i < end; i++)
                    {
                        char nc = objJson[i];
                        if (nc == '"' && (i == 0 || objJson[i - 1] != '\\')) inStr = !inStr;
                        if (inStr) continue;
                        if (nc == '{' || nc == '[') depth++;
                        else if (nc == '}' || nc == ']')
                        {
                            depth--;
                            if (depth == 0) { i++; break; }
                        }
                    }
                    val = objJson.Substring(valStart, i - valStart).Trim();
                }
                else
                {
                    int valStart = i;
                    while (i < end && objJson[i] != ',' && objJson[i] != '}') i++;
                    val = objJson.Substring(valStart, i - valStart).Trim();
                    if (val == "null") val = "";
                }

                if (!string.IsNullOrEmpty(key))
                    dict[key] = val;
            }

            return dict;
        }

        private static string ReadJsonString(string s, ref int index)
        {
            if (index >= s.Length || s[index] != '"') return "";
            index++; // skip opening quote
            StringBuilder sb = new StringBuilder();
            while (index < s.Length)
            {
                char c = s[index++];
                if (c == '\\' && index < s.Length)
                {
                    char esc = s[index++];
                    switch (esc)
                    {
                        case '"': sb.Append('"'); break;
                        case '\\': sb.Append('\\'); break;
                        case '/': sb.Append('/'); break;
                        case 'n': sb.Append('\n'); break;
                        case 'r': sb.Append('\r'); break;
                        case 't': sb.Append('\t'); break;
                        case 'u':
                            if (index + 4 <= s.Length)
                            {
                                int code;
                                if (int.TryParse(s.Substring(index, 4), NumberStyles.HexNumber, CultureInfo.InvariantCulture, out code))
                                    sb.Append((char)code);
                                index += 4;
                            }
                            break;
                        default: sb.Append(esc); break;
                    }
                }
                else if (c == '"')
                {
                    break;
                }
                else
                {
                    sb.Append(c);
                }
            }
            return sb.ToString();
        }

        private static string UnquoteJsonScalar(string raw)
        {
            if (string.IsNullOrEmpty(raw)) return "";
            string t = raw.Trim();
            if (t.Length >= 2 && t.StartsWith("\"") && t.EndsWith("\""))
            {
                int idx = 0;
                return ReadJsonString(t, ref idx);
            }
            return t == "null" ? "" : t;
        }

        public static string PrettyPrintJson(string raw)
        {
            if (string.IsNullOrWhiteSpace(raw)) return "";
            StringBuilder sb = new StringBuilder();
            int indent = 0;
            bool inStr = false;

            for (int i = 0; i < raw.Length; i++)
            {
                char c = raw[i];
                if (c == '"' && (i == 0 || raw[i - 1] != '\\'))
                {
                    inStr = !inStr;
                    sb.Append(c);
                    continue;
                }

                if (inStr)
                {
                    sb.Append(c);
                    continue;
                }

                if (char.IsWhiteSpace(c)) continue;

                switch (c)
                {
                    case '{':
                    case '[':
                        sb.Append(c);
                        sb.AppendLine();
                        indent++;
                        sb.Append(new string(' ', indent * 2));
                        break;
                    case '}':
                    case ']':
                        sb.AppendLine();
                        indent = Math.Max(0, indent - 1);
                        sb.Append(new string(' ', indent * 2));
                        sb.Append(c);
                        break;
                    case ',':
                        sb.Append(c);
                        sb.AppendLine();
                        sb.Append(new string(' ', indent * 2));
                        break;
                    case ':':
                        sb.Append(": ");
                        break;
                    default:
                        sb.Append(c);
                        break;
                }
            }
            return sb.ToString();
        }

        public static string EscapeJson(string s)
        {
            if (string.IsNullOrEmpty(s)) return "";
            return s.Replace("\\", "\\\\")
                    .Replace("\"", "\\\"")
                    .Replace("\r", "\\r")
                    .Replace("\n", "\\n")
                    .Replace("\t", "\\t");
        }

        #endregion
    }

    /// <summary>
    /// Built-in SystemPlugin exposing OS intelligence functions and commands directly to Uvel XML.
    /// </summary>
    public class UvelSystemPlugin : IUvelPlugin
    {
        public string Name { get { return "SystemPlugin"; } }
        public string Version { get { return "1.0"; } }
        public string Description { get { return "OS folders, Downloads scanner, Recycle Bin, Explorer integration"; } }

        public void OnLoad(WpfEngine engine)
        {
            engine.RegisterFunction("sys.folder", delegate(string args)
            {
                return UvelSystemApi.GetSpecialFolder(args);
            });

            engine.RegisterFunction("sys.downloads", delegate(string args)
            {
                return UvelSystemApi.GetDownloadsPath();
            });

            engine.RegisterFunction("sys.latest", delegate(string args)
            {
                string[] parts = (args ?? "").Split(new char[] { ',' }, 2);
                string folder = parts.Length > 0 && !string.IsNullOrWhiteSpace(parts[0]) ? parts[0].Trim() : "$Downloads";
                string ext = parts.Length > 1 ? parts[1].Trim() : "*";
                UvelSystemApi.UvelFileRecord rec = UvelSystemApi.GetLatestFile(folder, ext);
                return rec != null ? rec.FullPath : "";
            });

            engine.RegisterFunction("sys.kind", delegate(string args)
            {
                return UvelSystemApi.ClassifyExtension(Path.GetExtension(args ?? ""));
            });

            engine.RegisterFunction("sys.humansize", delegate(string args)
            {
                long b = 0;
                long.TryParse(args, out b);
                return UvelSystemApi.FormatBytes(b);
            });

            engine.RegisterCommand("sys.open", delegate(XmlNode node, object sender)
            {
                string target = node.Attributes != null && node.Attributes["Path"] != null
                    ? node.Attributes["Path"].Value
                    : (node.Attributes != null && node.Attributes["Url"] != null ? node.Attributes["Url"].Value : "");
                target = engine.GetLogicRunner().ResolveTemplate(target);
                UvelSystemApi.OpenWithDefaultApp(target);
                return true;
            });

            engine.RegisterCommand("sys.reveal", delegate(XmlNode node, object sender)
            {
                string target = node.Attributes != null && node.Attributes["Path"] != null ? node.Attributes["Path"].Value : "";
                target = engine.GetLogicRunner().ResolveTemplate(target);
                UvelSystemApi.RevealInExplorer(target);
                return true;
            });

            engine.RegisterCommand("sys.trash", delegate(XmlNode node, object sender)
            {
                string target = node.Attributes != null && node.Attributes["Path"] != null ? node.Attributes["Path"].Value : "";
                target = engine.GetLogicRunner().ResolveTemplate(target);
                UvelSystemApi.DeleteFile(target, true);
                return true;
            });
        }

        public void OnUnload(WpfEngine engine) { }
        public void OnEvent(WpfEngine engine, string eventName, object data) { }
    }
}
