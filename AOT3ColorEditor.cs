// AOT3 Color Editor - GPL-3.0-or-later.
// Save cipher format was documented by Lucasifium/universal-save-editor.
// This tool reads tables and palettes from the user's own AOT3 installation.
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Web.Script.Serialization;
using System.Windows.Forms;

[assembly: System.Reflection.AssemblyTitle("AOT3 Color Editor")]
[assembly: System.Reflection.AssemblyProduct("AOT3 Color Editor")]
[assembly: System.Reflection.AssemblyVersion("1.1.0.0")]
[assembly: System.Reflection.AssemblyFileVersion("1.1.0.0")]

namespace AOT3ColorEditor
{
    static class Program
    {
        [STAThread]
        static void Main(string[] args)
        {
            if (args.Length == 4 && args[0] == "--self-test")
            {
                try { SelfTest.Run(args[1], args[2], args[3]); Console.WriteLine("PASS"); Environment.ExitCode = 0; }
                catch (Exception ex) { Console.Error.WriteLine(ex); Environment.ExitCode = 1; }
                return;
            }
            Application.EnableVisualStyles();
            Application.SetCompatibleTextRenderingDefault(false);
            Application.Run(new EditorForm());
        }
    }

    static class Bytes
    {
        public static byte[] Slice(byte[] b, int offset, int count)
        {
            if (offset < 0 || count < 0 || offset > b.Length - count) throw new InvalidDataException("File is shorter than expected.");
            byte[] result = new byte[count]; Buffer.BlockCopy(b, offset, result, 0, count); return result;
        }
        public static bool Equal(byte[] a, byte[] b) { return a.SequenceEqual(b); }
        public static string Sha(byte[] b)
        {
            using (SHA256 h = SHA256.Create()) return BitConverter.ToString(h.ComputeHash(b)).Replace("-", "");
        }
        public static void Require(bool condition, string message) { if (!condition) throw new InvalidDataException(message); }
    }

    static class Editions
    {
        public const string Chunk = "00000021.bin";
        public static string Folder(bool demo) { return demo ? "AOT3_Demo" : "AOT3"; }
        public static string Title(bool demo) { return demo ? "Steam demo" : "Full game"; }
        public static bool IsDemo(string path)
        {
            string name = Path.GetFileName(path);
            if (String.Equals(name, "AOT3_Demo.exe", StringComparison.OrdinalIgnoreCase)) return true;
            Bytes.Require(String.Equals(name, "AOT3.exe", StringComparison.OrdinalIgnoreCase),
                "Choose AOT3.exe or AOT3_Demo.exe.");
            return false;
        }
        public static bool CheckPair(string exe, string save, bool demo)
        {
            Bytes.Require(IsDemo(exe) == demo, "The selected executable belongs to the other edition.");
            Bytes.Require(String.Equals(Path.GetFileName(save), Chunk, StringComparison.OrdinalIgnoreCase),
                "Choose the 00000021.bin file in the save folder.");
            // Copied slots outside the usual game directories can be selected manually.
            DirectoryInfo slot = new FileInfo(save).Directory;
            for (DirectoryInfo d = slot; d != null; d = d.Parent)
            {
                if (d.Name.Equals(Folder(!demo), StringComparison.OrdinalIgnoreCase))
                    throw new InvalidDataException("This save belongs to the other edition. Choose the matching save.");
                if (d.Name.Equals(Folder(demo), StringComparison.OrdinalIgnoreCase)) return true;
            }
            return false;
        }
        static IEnumerable<string> SteamLibraries()
        {
            var roots = new List<string>();
            try
            {
                string path = Microsoft.Win32.Registry.GetValue(@"HKEY_CURRENT_USER\Software\Valve\Steam", "SteamPath", null) as string;
                if (!String.IsNullOrEmpty(path)) roots.Add(path);
            }
            catch (System.Security.SecurityException) { }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
            roots.Add(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86), "Steam"));
            foreach (string root in roots.Distinct(StringComparer.OrdinalIgnoreCase))
            {
                yield return root;
                string[] lines;
                try { lines = File.ReadAllLines(Path.Combine(root, "steamapps", "libraryfolders.vdf")); }
                catch (IOException) { continue; }
                catch (UnauthorizedAccessException) { continue; }
                foreach (string line in lines)
                {
                    string[] parts = line.Split('"');
                    if (parts.Length < 5 || parts[1] != "path") continue;
                    string library = parts[3].Replace(@"\\", @"\");
                    if (Path.IsPathRooted(library)) yield return library;
                }
            }
        }
        public static string FindExe(bool demo)
        {
            string name = Folder(demo);
            var dirs = new List<string> { AppDomain.CurrentDomain.BaseDirectory };
            dirs.AddRange(SteamLibraries().Select(root => Path.Combine(root, "steamapps", "common", name)));
            return dirs.Select(dir => Path.Combine(dir, name + ".exe")).FirstOrDefault(File.Exists) ?? "";
        }
        public static string FindSave(bool demo, string local)
        {
            string root = Path.Combine(local, "KoeiTecmo", Folder(demo));
            if (!Directory.Exists(root)) return "";
            try
            {
                var profiles = Directory.GetDirectories(root).Where(dir =>
                    Path.GetFileName(dir).All(c => c >= '0' && c <= '9')).ToList();
                if (demo) profiles.Insert(0, root);
                var choices = profiles.SelectMany(dir => Directory.GetDirectories(dir))
                    .Where(dir => {
                        string name = Path.GetFileName(dir).ToUpperInvariant();
                        return name == "AUTOSAVE" || (!demo && name.StartsWith("SAVEDATA") &&
                            name.Substring(8).All(c => c >= '0' && c <= '9'));
                    }).Select(dir => Path.Combine(dir, Chunk)).Where(File.Exists)
                    .OrderBy(path => {
                        string slot = Path.GetFileName(Path.GetDirectoryName(path)).ToUpperInvariant();
                        return slot == "SAVEDATA1" ? 0 : slot == "AUTOSAVE" ? 2 : 1;
                    }).ThenByDescending(File.GetLastWriteTimeUtc);
                return choices.FirstOrDefault() ?? "";
            }
            catch (IOException) { return ""; }
            catch (UnauthorizedAccessException) { return ""; }
        }
    }

    sealed class GameKeys
    {
        public byte[] SaveKey, SaveIv, SaveTail, ArcKey, ArcIv;
        public GameKeys(string exePath)
        {
            byte[] exe = File.ReadAllBytes(exePath);
            // Steam 1.04.00 moved the save and archive tables independently.
            // The demo and the preceding full release keep their original layouts.
            bool demo = Editions.IsDemo(exePath);
            bool legacy = !demo && Bytes.Sha(exe) ==
                "7025ED923EE5561D4102F3BCB33739039347076D05E8F7625DA41D4D374FEE13";
            int table = 0x362E310, saveOffset = 0x3642738, archiveOffset = 0x3F2B3F4;
            if (demo)
            {
                table -= 0x2CE0; saveOffset -= 0x120D0; archiveOffset -= 0x17260;
            }
            else if (!legacy)
            {
                table += 0x400; saveOffset += 0x400; archiveOffset -= 0x46A0;
            }
            SaveTail = Bytes.Slice(exe, table, 19 * 16);
            SaveIv = Bytes.Slice(exe, table + SaveTail.Length, 256 * 16);
            SaveKey = Bytes.Slice(exe, saveOffset, 32);
            byte[] rawArcKey = Bytes.Slice(exe, archiveOffset, 32);
            Bytes.Require(Bytes.Sha(SaveTail.Concat(SaveIv).Concat(SaveKey).Concat(rawArcKey).ToArray()) ==
                "BAE275DDE8ECCA414EBD3F9B1D8AFC68DF2EB3035E0EEC293AAB4BEDFDC1092A",
                "Unrecognized " + Editions.Title(demo) + " build. Check the game version and executable.");
            ArcKey = new byte[32];
            for (int i = 0; i < 32; i += 4)
                for (int j = 0; j < 4; j++) ArcKey[i + j] = rawArcKey[i + 3 - j];
            ArcIv = Iv(0x22);
        }
        public byte[] Iv(int index) { return Bytes.Slice(SaveIv, index * 16, 16); }
    }

    static class Cipher
    {
        public static byte[] Aes(byte[] input, byte[] key, byte[] iv, bool encrypt)
        {
            if (input.Length == 0) return new byte[0];
            Bytes.Require(input.Length % 16 == 0, "AES input is not block aligned.");
            using (System.Security.Cryptography.Aes a = System.Security.Cryptography.Aes.Create())
            {
                a.KeySize = 256; a.BlockSize = 128; a.Mode = CipherMode.CBC; a.Padding = PaddingMode.None;
                a.Key = key; a.IV = iv;
                using (ICryptoTransform t = encrypt ? a.CreateEncryptor() : a.CreateDecryptor())
                    return t.TransformFinalBlock(input, 0, input.Length);
            }
        }
        public static byte[] Tail(byte[] input, byte[] prev, byte[] table, bool encrypt)
        {
            byte[] output = new byte[input.Length]; int c = prev[0];
            for (int j = 0; j < input.Length; j++)
            {
                byte b = (byte)(input[j] ^ prev[j] ^ table[(c % 19) * 16 + j]);
                output[j] = b; c = encrypt ? b : input[j];
            }
            return output;
        }
    }

    sealed class SaveDocument
    {
        const string HairKey = "53B6DEEC", IrisKey = "E623567A";
        readonly GameKeys keys;
        readonly JavaScriptSerializer json = new JavaScriptSerializer();
        readonly byte[] original;
        public string OriginalHash { get { return Bytes.Sha(original); } }
        readonly int capacity;
        public readonly object[] Root;
        public SaveDocument(string path, GameKeys gameKeys)
        {
            keys = gameKeys; json.MaxJsonLength = 10000000;
            original = File.ReadAllBytes(path); capacity = original.Length;
            byte[] plain = Decrypt(original);
            Bytes.Require(Bytes.Equal(original, Encrypt(plain)), "Save cipher round-trip failed; refusing to edit.");
            Root = json.DeserializeObject(Encoding.UTF8.GetString(plain)) as object[];
            Bytes.Require(Root != null && Root.Length > 0, "Save JSON has an unexpected shape.");
            Bytes.Require(Swatches(false).Length == 16 && Swatches(true).Length == 16, "Color swatches were not found.");
        }
        public Dictionary<string, object>[] Swatches(bool iris)
        {
            Dictionary<string, object> top = Root[0] as Dictionary<string, object>;
            Bytes.Require(top != null && top.ContainsKey(iris ? IrisKey : HairKey), "Missing hair or iris swatches.");
            object[] source = top[iris ? IrisKey : HairKey] as object[];
            Bytes.Require(source != null, "Unexpected swatch list.");
            var slots = source.Select(x => x as Dictionary<string, object>).ToArray();
            Bytes.Require(slots.All(s => s != null && s.ContainsKey("isSetColor") &&
                s.ContainsKey("pickerPosX") && s.ContainsKey("pickerPosY") && s.ContainsKey("brightness")),
                "The save uses an unsupported swatch format.");
            return slots;
        }
        public byte[] WithColor(bool iris, int slot, Match match)
        {
            Bytes.Require(slot >= 0 && slot < 16, "Swatch slot must be 1 through 16.");
            // Stage the changed slot separately so a failed write leaves the loaded save intact.
            var top = (Dictionary<string, object>)Root[0];
            var slots = (object[])top[iris ? IrisKey : HairKey];
            var current = (Dictionary<string, object>)slots[slot];
            var edited = new Dictionary<string, object>(current);
            edited["pickerPosX"] = match.X; edited["pickerPosY"] = match.Y;
            edited["brightness"] = match.Brightness; edited["isSetColor"] = true;
            slots[slot] = edited;
            try { return Encrypt(Encoding.UTF8.GetBytes(json.Serialize(Root))); }
            finally { slots[slot] = current; }
        }
        byte[] Decrypt(byte[] blob)
        {
            Bytes.Require(blob.Length >= 12 && Encoding.ASCII.GetString(blob, 0, 4) == "IYOU" && BitConverter.ToInt32(blob, 4) == 2,
                "Choose appearance chunk 00000021.bin from an AOT3 save slot.");
            int length = BitConverter.ToInt32(Cipher.Tail(Bytes.Slice(blob, 8, 4), keys.Iv(21), keys.SaveTail, false), 0);
            Bytes.Require(length > 0 && length <= blob.Length - 12, "Invalid encrypted save length.");
            byte[] body = Bytes.Slice(blob, 12, length);
            int full = length / 16 * 16; byte[] iv = keys.Iv((length + 1) & 255);
            byte[] first = Cipher.Aes(Bytes.Slice(body, 0, full), keys.SaveKey, iv, false);
            byte[] prev = full > 0 ? Bytes.Slice(body, full - 16, 16) : iv;
            byte[] last = Cipher.Tail(Bytes.Slice(body, full, length - full), prev, keys.SaveTail, false);
            byte[] result = new byte[length]; Buffer.BlockCopy(first, 0, result, 0, first.Length);
            Buffer.BlockCopy(last, 0, result, first.Length, last.Length);
            Bytes.Require(result[0] == (byte)'[', "Save decryption failed; unsupported game version or key.");
            return result;
        }
        byte[] Encrypt(byte[] plain)
        {
            int length = plain.Length;
            Bytes.Require(length > 0 && length <= capacity - 12, "Edited save exceeds chunk capacity.");
            int full = length / 16 * 16; byte[] iv = keys.Iv((length + 1) & 255);
            byte[] first = Cipher.Aes(Bytes.Slice(plain, 0, full), keys.SaveKey, iv, true);
            byte[] prev = full > 0 ? Bytes.Slice(first, full - 16, 16) : iv;
            byte[] last = Cipher.Tail(Bytes.Slice(plain, full, length - full), prev, keys.SaveTail, true);
            byte[] result = new byte[capacity];
            Buffer.BlockCopy(Encoding.ASCII.GetBytes("IYOU"), 0, result, 0, 4);
            Buffer.BlockCopy(BitConverter.GetBytes(2), 0, result, 4, 4);
            Buffer.BlockCopy(Cipher.Tail(BitConverter.GetBytes(length), keys.Iv(21), keys.SaveTail, true), 0, result, 8, 4);
            Buffer.BlockCopy(first, 0, result, 12, first.Length);
            Buffer.BlockCopy(last, 0, result, 12 + first.Length, last.Length);
            return result;
        }
    }

    sealed class ArcPalette : IDisposable
    {
        const ulong FullHash = 0x4212EF241C2CBCB0UL;
        const ulong HairHash = 0x2631AED26A88A9ADUL;
        const ulong IrisHash = 0x8DB1973EE313043BUL;
        readonly GameKeys keys; readonly byte[] arc;
        public string OriginalHash { get { return Bytes.Sha(arc); } }
        readonly Dictionary<ulong, Tuple<int, int>> entries = new Dictionary<ulong, Tuple<int, int>>();
        readonly Bitmap hair, iris, full;
        public bool HairUnlocked { get { return Bytes.Equal(Encrypted(FullHash), Encrypted(HairHash)); } }
        public ArcPalette(string path, GameKeys gameKeys)
        {
            keys = gameKeys; arc = File.ReadAllBytes(path);
            Bytes.Require(arc.Length > 24 && BitConverter.ToUInt32(arc, 0) == 0x9186A482 && BitConverter.ToUInt32(arc, 4) == 1,
                "Unsupported data3.arc format.");
            long start = BitConverter.ToInt64(arc, 8); int stride = BitConverter.ToInt32(arc, 16); int count = BitConverter.ToInt32(arc, 20);
            Bytes.Require(start >= 24 && stride == 32 && count > 0 && count < 100000 && start <= arc.Length - (long)stride * count,
                "Invalid archive index.");
            for (int i = 0; i < count; i++)
            {
                int p = (int)(start + (long)i * stride); ulong hash = BitConverter.ToUInt64(arc, p);
                if (hash != FullHash && hash != HairHash && hash != IrisHash) continue;
                long size = BitConverter.ToInt64(arc, p + 16), offset = BitConverter.ToInt64(arc, p + 24);
                Bytes.Require(size == 786486 && offset >= start + (long)stride * count && offset <= arc.Length - size,
                    "Unexpected color BMP entry.");
                Bytes.Require(!entries.Values.Any(e => Math.Abs(offset - e.Item1) < size), "Overlapping color BMP entries.");
                Bytes.Require(!entries.ContainsKey(hash), "Duplicate color BMP entry.");
                entries.Add(hash, Tuple.Create((int)offset, (int)size));
            }
            Bytes.Require(entries.Count == 3, "Required color BMPs were not found in data3.arc.");
            full = Decode(FullHash); hair = Decode(HairHash); iris = Decode(IrisHash);
            // Verifies the tested palette mapping before editing anything.
            Bytes.Require(full.GetPixel(188, 29).ToArgb() == Color.FromArgb(100, 151, 255).ToArgb() &&
                iris.GetPixel(112, 29).ToArgb() == Color.FromArgb(100, 152, 255).ToArgb(),
                "Color palettes differ from the tested AOT3 version.");
        }
        byte[] Encrypted(ulong hash)
        {
            Tuple<int, int> e = entries[hash]; return Bytes.Slice(arc, e.Item1, e.Item2);
        }
        Bitmap Decode(ulong hash)
        {
            byte[] source = Encrypted(hash); int full = source.Length / 16 * 16;
            byte[] first = Cipher.Aes(Bytes.Slice(source, 0, full), keys.ArcKey, keys.ArcIv, false);
            byte[] prev = full > 0 ? Bytes.Slice(source, full - 16, 16) : keys.ArcIv;
            byte[] last = Cipher.Tail(Bytes.Slice(source, full, source.Length - full), prev, keys.SaveTail, false);
            byte[] bmp = new byte[source.Length]; Buffer.BlockCopy(first, 0, bmp, 0, first.Length);
            Buffer.BlockCopy(last, 0, bmp, first.Length, last.Length);
            Bytes.Require(bmp[0] == 'B' && bmp[1] == 'M', "Archive color BMP decryption failed.");
            using (MemoryStream s = new MemoryStream(bmp))
            using (Bitmap tmp = new Bitmap(s))
            {
                Bytes.Require(tmp.Width == 512 && tmp.Height == 512, "Unexpected color BMP size.");
                return new Bitmap(tmp);
            }
        }
        public Bitmap Image(bool irisColor) { return irisColor ? iris : hair; }
        public byte[] PatchedHairArchive()
        {
            if (HairUnlocked) return null;
            Bytes.Require(hair.GetPixel(416, 63).ToArgb() == Color.FromArgb(255, 127, 45).ToArgb(),
                "Hair palette is modified in an unknown way; refusing to replace it.");
            byte[] patched = (byte[])arc.Clone(); Tuple<int, int> target = entries[HairHash];
            byte[] replacement = Encrypted(FullHash);
            Buffer.BlockCopy(replacement, 0, patched, target.Item1, target.Item2);
            return patched;
        }
        public void Dispose() { full.Dispose(); hair.Dispose(); iris.Dispose(); }
    }

    sealed class Match
    {
        public int X, Y, Brightness; public Color Actual; public int Error;
    }
    static class Colors
    {
        public static Color Parse(string text)
        {
            string s = text.Trim().TrimStart('#');
            if (s.Length == 8)
            {
                Bytes.Require(s.Substring(6, 2).Equals("FF", StringComparison.OrdinalIgnoreCase), "AOT3 custom colors are opaque; alpha must be FF.");
                s = s.Substring(0, 6);
            }
            Bytes.Require(s.Length == 6, "Enter #RRGGBB or #RRGGBBFF.");
            int value; Bytes.Require(int.TryParse(s, System.Globalization.NumberStyles.HexNumber,
                System.Globalization.CultureInfo.InvariantCulture, out value), "Invalid hex color.");
            return Color.FromArgb((value >> 16) & 255, (value >> 8) & 255, value & 255);
        }
        public static string Hex(Color c) { return string.Format("#{0:X2}{1:X2}{2:X2}FF", c.R, c.G, c.B); }
        public static Color At(Bitmap bmp, int x, int y, int brightness)
        {
            if (x < 0 || x >= 512 || y < 0 || y >= 512 || brightness < 0 || brightness > 255) return Color.Empty;
            Color p = bmp.GetPixel(x, y);
            return Color.FromArgb(p.R * brightness / 255, p.G * brightness / 255, p.B * brightness / 255);
        }
        public static Match Find(Bitmap bmp, Color target)
        {
            Match best = null; int near = Math.Max(target.R, Math.Max(target.G, target.B));
            for (int y = 0; y < 512; y++)
            for (int x = 0; x < 512; x++)
            {
                Color p = bmp.GetPixel(x, y);
                for (int b = Math.Max(0, near - 2); b <= Math.Min(255, near + 2); b++)
                {
                    int r = p.R * b / 255, g = p.G * b / 255, bl = p.B * b / 255;
                    int error = Math.Abs(r - target.R) + Math.Abs(g - target.G) + Math.Abs(bl - target.B);
                    if (best == null || error < best.Error)
                    {
                        best = new Match { X = x, Y = y, Brightness = b, Actual = Color.FromArgb(r, g, bl), Error = error };
                        if (error == 0) return best;
                    }
                }
            }
            return best;
        }
    }

    static class SafeWrite
    {
        public static string Install(string originalPath, byte[] replacement, string label, string expectedHash)
        {
            string backupDir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                "AOT3ColorEditor", "Backups");
            return InstallWithBackup(originalPath, replacement, label, expectedHash, backupDir);
        }
        internal static string InstallWithBackup(string originalPath, byte[] replacement, string label,
            string expectedHash, string backupDir)
        {
            byte[] original = File.ReadAllBytes(originalPath);
            Bytes.Require(Bytes.Sha(original) == expectedHash, "File changed on disk. Load the save and palettes again.");
            Bytes.Require(original.Length == replacement.Length, "Replacement size changed unexpectedly.");
            Directory.CreateDirectory(backupDir);
            string id = Guid.NewGuid().ToString("N");
            string slot = Path.GetFileName(Path.GetDirectoryName(originalPath));
            slot = Path.GetFileName(originalPath) == Editions.Chunk && slot.Length <= 20 &&
                (slot.Equals("AUTOSAVE", StringComparison.OrdinalIgnoreCase) ||
                 slot.StartsWith("SAVEDATA", StringComparison.OrdinalIgnoreCase)) ? "-" + slot : "";
            string backup = Path.Combine(backupDir, DateTime.Now.ToString("yyyyMMdd-HHmmss-fff") + "-" + label +
                slot + "-" + id.Substring(0, 8) + "-" + Path.GetFileName(originalPath));
            using (var stream = new FileStream(backup, FileMode.CreateNew, FileAccess.Write, FileShare.None))
                stream.Write(original, 0, original.Length);
            Bytes.Require(Bytes.Sha(File.ReadAllBytes(backup)) == expectedHash, "Backup verification failed.");
            string temp = originalPath + "." + id + ".tmp";
            try
            {
                File.WriteAllBytes(temp, replacement);
                Bytes.Require(Bytes.Sha(File.ReadAllBytes(temp)) == Bytes.Sha(replacement), "Staged file verification failed.");
                Bytes.Require(Bytes.Sha(File.ReadAllBytes(originalPath)) == expectedHash,
                    "File changed during the edit. Load the save and palettes again.");
                File.Replace(temp, originalPath, null);
            }
            finally { if (File.Exists(temp)) File.Delete(temp); }
            // A cloud sync or another editor may have raced the replacement.
            // Keep the verified backup and leave any newer contents alone.
            try
            {
                Bytes.Require(Bytes.Sha(File.ReadAllBytes(originalPath)) == Bytes.Sha(replacement),
                    "The file changed again after saving.");
            }
            catch (Exception ex) { throw new IOException("Could not verify the saved file. Backup: " + backup, ex); }
            return backup;
        }
    }

    static class SelfTest
    {
        public static void Run(string exePath, string arcPath, string savePath)
        {
            GameKeys keys = new GameKeys(exePath);
            using (ArcPalette arc = new ArcPalette(arcPath, keys))
            {
                if (!arc.HairUnlocked)
                {
                    byte[] patched = arc.PatchedHairArchive();
                    string tempArc = Path.Combine(Path.GetTempPath(), "aot3-arc-selftest-" + Guid.NewGuid().ToString("N") + ".arc");
                    try
                    {
                        File.WriteAllBytes(tempArc, patched);
                        using (ArcPalette checkArc = new ArcPalette(tempArc, keys))
                        {
                            Bytes.Require(checkArc.HairUnlocked, "Hair archive patch failed.");
                            TestSwatches(savePath, keys, checkArc);
                        }
                    }
                    finally { if (File.Exists(tempArc)) File.Delete(tempArc); }
                    return;
                }
                TestSwatches(savePath, keys, arc);
            }
        }
        static void TestSwatches(string savePath, GameKeys keys, ArcPalette arc)
        {
            Color blue = Colors.Parse("#314A7DFF");
            foreach (bool isIris in new bool[] { false, true })
            {
                Match match = Colors.Find(arc.Image(isIris), blue);
                Bytes.Require(match.Error == 0 && match.X == (isIris ? 112 : 188) && match.Y == 29 &&
                    match.Brightness == 125, "Exact blue mapping changed.");
                SaveDocument save = new SaveDocument(savePath, keys);
                SaveDocument untouched = new SaveDocument(savePath, keys);
                byte[] updated = save.WithColor(isIris, 3, match);
                string temp = Path.Combine(Path.GetTempPath(), "aot3-color-selftest-" + Guid.NewGuid().ToString("N") + ".bin");
                try
                {
                    File.WriteAllBytes(temp, updated);
                    SaveDocument check = new SaveDocument(temp, keys);
                    Dictionary<string, object> s = check.Swatches(isIris)[3];
                    Bytes.Require(Convert.ToInt32(s["pickerPosX"]) == match.X && Convert.ToInt32(s["pickerPosY"]) == 29 &&
                        Convert.ToInt32(s["brightness"]) == 125 && Convert.ToBoolean(s["isSetColor"]), "Saved swatch mismatch.");
                    s.Clear();
                    foreach (KeyValuePair<string, object> field in untouched.Swatches(isIris)[3]) s[field.Key] = field.Value;
                    JavaScriptSerializer serializer = new JavaScriptSerializer { MaxJsonLength = 10000000 };
                    Bytes.Require(serializer.Serialize(check.Root) == serializer.Serialize(untouched.Root),
                        "Save edit changed fields outside the chosen swatch.");
                }
                finally { if (File.Exists(temp)) File.Delete(temp); }
            }
        }
    }

    sealed class EditorForm : Form
    {
        TextBox exeBox, saveBox, hexBox; ComboBox category; ListBox swatchList; Panel preview; Label status;
        GameKeys keys; ArcPalette arc; SaveDocument save;
        ComboBox edition;
        Button unlock, set;
        string loadedSave, loadedArc;
        bool knownSaveFolder;
        bool Demo { get { return edition.SelectedIndex == 2; } }
        string EditionName { get { return Editions.Title(Demo); } }
        string BackupLabel { get { return Demo ? "demo-" : "full-"; } }
        public EditorForm()
        {
            Text = "AOT3 Color Editor 1.1.0"; ClientSize = new Size(770, 530); FormBorderStyle = FormBorderStyle.FixedDialog;
            MaximizeBox = false; StartPosition = FormStartPosition.CenterScreen;
            Font = new Font("Segoe UI", 9F);
            AddLabel("Edition", 16, 18, 110);
            edition = new ComboBox { Left = 130, Top = 15, Width = 160, DropDownStyle = ComboBoxStyle.DropDownList };
            edition.Items.AddRange(new[] { "Choose edition...", "Full game", "Steam demo" });
            Controls.Add(edition);
            AddLabel("Each edition uses its own save and hair palette.", 308, 18, 444);
            AddLabel("Game executable", 16, 58, 110);
            exeBox = AddText(130, 55, 525, "");
            AddButton("Browse", 665, 52, 88, delegate { BrowseExe(); });
            AddLabel("Appearance save", 16, 98, 110);
            saveBox = AddText(130, 95, 525, "");
            AddButton("Browse", 665, 92, 88, delegate { BrowseSave(); });
            AddButton("Load save and palettes", 130, 134, 190, delegate { LoadFiles(); });
            unlock = AddButton("Unlock full hair colors", 330, 134, 196, delegate { PatchHair(); });
            AddLabel("Color", 16, 190, 100);
            category = new ComboBox { Left = 130, Top = 186, Width = 160, DropDownStyle = ComboBoxStyle.DropDownList };
            category.Items.AddRange(new object[] { "Hair / eyebrows", "Irises" }); category.SelectedIndex = 0;
            category.SelectedIndexChanged += delegate { RefreshSwatches(); }; Controls.Add(category);
            AddLabel("Custom swatches", 16, 232, 110);
            swatchList = new ListBox { Left = 130, Top = 230, Width = 310, Height = 220, Font = new Font("Consolas", 10F) };
            swatchList.SelectedIndexChanged += delegate { SelectSwatch(); }; Controls.Add(swatchList);
            AddLabel("Hex color", 470, 232, 82);
            hexBox = AddText(555, 229, 145, "#314A7DFF");
            preview = new Panel { Left = 707, Top = 229, Width = 46, Height = 26, BorderStyle = BorderStyle.FixedSingle,
                BackColor = Color.FromArgb(49, 74, 125) }; Controls.Add(preview);
            hexBox.TextChanged += delegate { try { preview.BackColor = Colors.Parse(hexBox.Text); } catch { } };
            set = AddButton("Set selected swatch", 470, 275, 230, delegate { SetColor(); });
            AddLabel("Choose the swatch in game after editing, then save your character.", 470, 325, 280);
            status = AddLabel("", 16, 464, 738);
            status.Height = 62;
            exeBox.TextChanged += delegate { InvalidateFiles(); };
            saveBox.TextChanged += delegate { InvalidateFiles(); };
            edition.SelectedIndexChanged += delegate { SelectEdition(); };
            bool full = File.Exists(Editions.FindExe(false)), demo = File.Exists(Editions.FindExe(true));
            edition.SelectedIndex = full == demo ? 0 : (demo ? 2 : 1);
        }
        Label AddLabel(string text, int x, int y, int width)
        {
            Label l = new Label { Text = text, Left = x, Top = y, Width = width, Height = 42, AutoSize = false };
            Controls.Add(l); return l;
        }
        TextBox AddText(int x, int y, int width, string text)
        {
            TextBox t = new TextBox { Left = x, Top = y, Width = width, Text = text }; Controls.Add(t); return t;
        }
        Button AddButton(string text, int x, int y, int width, EventHandler click)
        {
            Button b = new Button { Text = text, Left = x, Top = y, Width = width, Height = 30 };
            b.Click += click; Controls.Add(b); return b;
        }
        void InvalidateFiles()
        {
            if (arc != null) arc.Dispose();
            arc = null; keys = null; save = null; loadedSave = null; loadedArc = null;
            swatchList.Items.Clear();
            unlock.Enabled = set.Enabled = false;
            status.Text = edition.SelectedIndex <= 0 ? "Choose Full game or Steam demo to find its files." :
                EditionName + " selected. Check both paths and choose Load save and palettes.";
        }
        void SelectEdition()
        {
            InvalidateFiles();
            if (edition.SelectedIndex <= 0) { exeBox.Clear(); saveBox.Clear(); return; }
            exeBox.Text = Editions.FindExe(Demo);
            saveBox.Text = Editions.FindSave(Demo, Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData));
            if (exeBox.Text.Length == 0) status.Text = "Browse to " + Editions.Folder(Demo) + ".exe after installation.";
            else if (saveBox.Text.Length == 0) status.Text = "Save a character in " + EditionName + " first, or browse to 00000021.bin.";
        }
        void BrowseExe()
        {
            using (OpenFileDialog d = new OpenFileDialog { Filter = "AOT3 or Steam demo|AOT3.exe;AOT3_Demo.exe" })
                if (d.ShowDialog(this) == DialogResult.OK)
                {
                    try { edition.SelectedIndex = Editions.IsDemo(d.FileName) ? 2 : 1; exeBox.Text = d.FileName; }
                    catch (Exception ex) { ShowError(ex); }
                }
        }
        void BrowseSave()
        {
            using (OpenFileDialog d = new OpenFileDialog { Filter = "AOT3 appearance save|00000021.bin|All files|*.*", FileName = "00000021.bin" })
                if (d.ShowDialog(this) == DialogResult.OK) saveBox.Text = d.FileName;
        }
        bool ClosedGame()
        {
            if (Process.GetProcessesByName("AOT3").Length == 0 && Process.GetProcessesByName("AOT3_Demo").Length == 0) return true;
            MessageBox.Show(this, "Save your character and close both editions before editing.", "AOT3 is running");
            return false;
        }
        void LoadFiles()
        {
            try
            {
                InvalidateFiles();
                Bytes.Require(edition.SelectedIndex > 0, "Select Full game or Steam demo first.");
                string exe = exeBox.Text.Trim().Trim('"');
                string file = saveBox.Text.Trim().Trim('"');
                Bytes.Require(File.Exists(exe), "Browse to " + Editions.Folder(Demo) + ".exe.");
                Bytes.Require(File.Exists(file), "Save your character, then browse to 00000021.bin.");
                loadedSave = Path.GetFullPath(file);
                exe = Path.GetFullPath(exe);
                knownSaveFolder = Editions.CheckPair(exe, loadedSave, Demo);
                loadedArc = Path.Combine(Path.GetDirectoryName(exe), "asset", "archive", "data3.arc");
                keys = new GameKeys(exe);
                arc = new ArcPalette(loadedArc, keys);
                save = new SaveDocument(loadedSave, keys);
                RefreshSwatches();
                set.Enabled = true;
                unlock.Enabled = !arc.HairUnlocked;
                status.Text = EditionName + " loaded. Full hair colors " + (arc.HairUnlocked ? "unlocked" : "locked") + ".";
            }
            catch (Exception ex) { InvalidateFiles(); ShowError(ex); }
        }
        void RefreshSwatches()
        {
            if (save == null || arc == null) return;
            bool iris = category.SelectedIndex == 1;
            int old = swatchList.SelectedIndex;
            swatchList.Items.Clear();
            foreach (Dictionary<string, object> s in save.Swatches(iris))
            {
                int slot = swatchList.Items.Count + 1;
                string value = "empty";
                if (Convert.ToBoolean(s["isSetColor"]))
                {
                    Color c = Colors.At(arc.Image(iris), Convert.ToInt32(s["pickerPosX"]),
                        Convert.ToInt32(s["pickerPosY"]), Convert.ToInt32(s["brightness"]));
                    value = c.IsEmpty ? "unknown" : Colors.Hex(c);
                }
                swatchList.Items.Add(string.Format("{0,2}. {1}", slot, value));
            }
            if (old >= 0 && old < 16) swatchList.SelectedIndex = old;
            else
            {
                int firstEmpty = swatchList.Items.Cast<string>().ToList().FindIndex(x => x.Contains("empty"));
                swatchList.SelectedIndex = firstEmpty >= 0 ? firstEmpty : 0;
            }
        }
        void SelectSwatch()
        {
            if (save == null || arc == null || swatchList.SelectedIndex < 0) return;
            Dictionary<string, object> s = save.Swatches(category.SelectedIndex == 1)[swatchList.SelectedIndex];
            if (!Convert.ToBoolean(s["isSetColor"])) return;
            Color c = Colors.At(arc.Image(category.SelectedIndex == 1), Convert.ToInt32(s["pickerPosX"]),
                Convert.ToInt32(s["pickerPosY"]), Convert.ToInt32(s["brightness"]));
            if (!c.IsEmpty) hexBox.Text = Colors.Hex(c);
        }
        void SetColor()
        {
            string backup = null;
            bool writing = false;
            try
            {
                if (save == null || arc == null) throw new InvalidOperationException("Load a save and the palettes first.");
                if (swatchList.SelectedIndex < 0) throw new InvalidOperationException("Select a custom swatch slot.");
                if (!ClosedGame()) return;
                bool iris = category.SelectedIndex == 1;
                Color target = Colors.Parse(hexBox.Text);
                Match match = Colors.Find(arc.Image(iris), target);
                if (!iris && !arc.HairUnlocked && match.Error > 3)
                    throw new InvalidOperationException("This hair color is outside the original warm palette. Unlock full hair colors first.");
                if (match.Error > 12)
                    throw new InvalidOperationException("This exact color is not available in the picker. Closest: " + Colors.Hex(match.Actual));
                int slot = swatchList.SelectedIndex;
                bool replace = Convert.ToBoolean(save.Swatches(iris)[slot]["isSetColor"]);
                if ((replace || !knownSaveFolder) &&
                    MessageBox.Show(this, (replace ? "Replace" : "Set") + " " + EditionName + " swatch " + (slot + 1) +
                        " with " + Colors.Hex(match.Actual) + "?\n\n" + loadedSave + "\n\nA backup will be created first.",
                        "Confirm swatch", MessageBoxButtons.YesNo, MessageBoxIcon.Question) != DialogResult.Yes) return;
                if (!ClosedGame()) return;
                writing = true;
                Bytes.Require(Bytes.Sha(File.ReadAllBytes(loadedArc)) == arc.OriginalHash,
                    "The palette changed. Load the save and palettes again.");
                byte[] edited = save.WithColor(iris, slot, match);
                backup = SafeWrite.Install(loadedSave, edited, BackupLabel + (iris ? "iris" : "hair"), save.OriginalHash);
                save = new SaveDocument(loadedSave, keys);
                RefreshSwatches(); swatchList.SelectedIndex = slot;
                status.Text = EditionName + " saved slot " + (slot + 1) + " as " + Colors.Hex(match.Actual) + ". Backup: " + backup;
                if (match.Error > 0)
                    MessageBox.Show(this, "The closest available color was saved as " + Colors.Hex(match.Actual) +
                        ".", "Nearest available color");
            }
            catch (Exception ex)
            {
                if (writing) InvalidateFiles();
                ShowError(ex, backup);
            }
        }
        void PatchHair()
        {
            string backup = null;
            try
            {
                if (arc == null || save == null) throw new InvalidOperationException("Load the save and palettes first.");
                if (!ClosedGame()) return;
                if (arc.HairUnlocked) { status.Text = "Full hair colors are already unlocked."; return; }
                if (MessageBox.Show(this, "Unlock full hair colors for " + EditionName + "?\n\n" + loadedArc +
                    "\n\nA backup will be created before the archive changes.", "Confirm hair palette",
                    MessageBoxButtons.YesNo, MessageBoxIcon.Question) != DialogResult.Yes) return;
                if (!ClosedGame()) return;
                Bytes.Require(Bytes.Sha(File.ReadAllBytes(loadedSave)) == save.OriginalHash,
                    "The save changed. Load the save and palettes again.");
                byte[] edited = arc.PatchedHairArchive();
                backup = SafeWrite.Install(loadedArc, edited, BackupLabel + "data3", arc.OriginalHash);
                arc.Dispose(); arc = null; arc = new ArcPalette(loadedArc, keys);
                Bytes.Require(arc.HairUnlocked, "Hair palette patch did not persist.");
                unlock.Enabled = false;
                RefreshSwatches();
                status.Text = EditionName + " hair colors unlocked. Archive backup: " + backup;
                MessageBox.Show(this, "Full hair colors are unlocked for " + EditionName +
                    ". Select a custom color in the character editor. The gradient may still look warm.",
                    "Hair picker patched");
            }
            catch (Exception ex) { InvalidateFiles(); ShowError(ex, backup); }
        }
        void ShowError(Exception ex, string backup = null)
        {
            string message = backup == null ? ex.Message :
                "The change was saved, but the editor could not reload it.\n\n" + ex.Message + "\n\nBackup: " + backup;
            status.Text = message;
            MessageBox.Show(this, message, "AOT3 Color Editor", MessageBoxButtons.OK, MessageBoxIcon.Error);
        }
        protected override void OnFormClosed(FormClosedEventArgs e) { if (arc != null) arc.Dispose(); base.OnFormClosed(e); }
    }
}
