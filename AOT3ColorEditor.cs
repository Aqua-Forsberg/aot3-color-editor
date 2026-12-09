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

    sealed class GameKeys
    {
        public byte[] SaveKey, SaveIv, SaveTail, ArcKey, ArcIv;
        public GameKeys(string exePath)
        {
            byte[] exe = File.ReadAllBytes(exePath);
            Bytes.Require(exe.Length > 0x3F2B414, "Unsupported AOT3.exe size.");
            SaveKey = Bytes.Slice(exe, 0x3642738, 32);
            SaveIv = Bytes.Slice(exe, 0x362E440, 256 * 16);
            SaveTail = Bytes.Slice(exe, 0x362E310, 19 * 16);
            byte[] rawArcKey = Bytes.Slice(exe, 0x3F2B3F4, 32);
            ArcKey = new byte[32];
            for (int i = 0; i < 32; i += 4)
                for (int j = 0; j < 4; j++) ArcKey[i + j] = rawArcKey[i + 3 - j];
            ArcIv = Bytes.Slice(exe, 0x362E660, 16);
            // These are short version guards; later validation checks decrypted save and BMPs.
            Bytes.Require(SaveIv[0] == 0xE1 && SaveIv[1] == 0xC1 && SaveTail[0] == 0x30,
                "Unsupported AOT3.exe tables. This tool is for the tested PC build.");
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
            return source.Select(x => x as Dictionary<string, object>).ToArray();
        }
        public byte[] WithColor(bool iris, int slot, Match match)
        {
            Bytes.Require(slot >= 0 && slot < 16, "Swatch slot must be 1 through 16.");
            Dictionary<string, object> s = Swatches(iris)[slot];
            s["pickerPosX"] = match.X; s["pickerPosY"] = match.Y;
            s["brightness"] = match.Brightness; s["isSetColor"] = true;
            byte[] plain = Encoding.UTF8.GetBytes(json.Serialize(Root));
            return Encrypt(plain);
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
        readonly Dictionary<ulong, Tuple<int, int>> entries = new Dictionary<ulong, Tuple<int, int>>();
        readonly Bitmap hair, iris, full;
        public bool HairUnlocked { get { return Bytes.Equal(Encrypted(FullHash), Encrypted(HairHash)); } }
        public ArcPalette(string path, GameKeys gameKeys)
        {
            keys = gameKeys; arc = File.ReadAllBytes(path);
            Bytes.Require(arc.Length > 24 && BitConverter.ToUInt32(arc, 0) == 0x9186A482 && BitConverter.ToUInt32(arc, 4) == 1,
                "Unsupported data3.arc format.");
            long start = BitConverter.ToInt64(arc, 8); int stride = BitConverter.ToInt32(arc, 16); int count = BitConverter.ToInt32(arc, 20);
            Bytes.Require(start >= 24 && stride == 32 && count > 0 && count < 100000 && start + (long)stride * count <= arc.Length,
                "Invalid archive index.");
            for (int i = 0; i < count; i++)
            {
                int p = (int)(start + (long)i * stride); ulong hash = BitConverter.ToUInt64(arc, p);
                if (hash != FullHash && hash != HairHash && hash != IrisHash) continue;
                long size = BitConverter.ToInt64(arc, p + 16), offset = BitConverter.ToInt64(arc, p + 24);
                Bytes.Require(size == 786486 && offset >= 0 && offset + size <= arc.Length, "Unexpected color BMP entry.");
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
        public static string Install(string originalPath, byte[] replacement, string label)
        {
            byte[] original = File.ReadAllBytes(originalPath);
            Bytes.Require(original.Length == replacement.Length, "Replacement size changed unexpectedly.");
            string backupDir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                "AOT3ColorEditor", "Backups");
            Directory.CreateDirectory(backupDir);
            string backup = Path.Combine(backupDir, DateTime.Now.ToString("yyyyMMdd-HHmmss-fff") + "-" + label + "-" + Path.GetFileName(originalPath));
            File.WriteAllBytes(backup, original);
            Bytes.Require(Bytes.Sha(File.ReadAllBytes(backup)) == Bytes.Sha(original), "Backup verification failed.");
            string temp = originalPath + ".aot3-color-editor.tmp";
            try
            {
                File.WriteAllBytes(temp, replacement);
                Bytes.Require(Bytes.Sha(File.ReadAllBytes(temp)) == Bytes.Sha(replacement), "Staged file verification failed.");
                File.Replace(temp, originalPath, null);
                Bytes.Require(Bytes.Sha(File.ReadAllBytes(originalPath)) == Bytes.Sha(replacement), "Installed file verification failed.");
            }
            catch
            {
                if (File.Exists(temp)) File.Delete(temp);
                if (File.Exists(originalPath) && Bytes.Sha(File.ReadAllBytes(originalPath)) != Bytes.Sha(original))
                    File.Copy(backup, originalPath, true);
                throw;
            }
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
                            Bytes.Require(checkArc.HairUnlocked, "Hair archive patch failed.");
                    }
                    finally { if (File.Exists(tempArc)) File.Delete(tempArc); }
                    return;
                }
                Color blue = Colors.Parse("#314A7DFF");
                Match hair = Colors.Find(arc.Image(false), blue), iris = Colors.Find(arc.Image(true), blue);
                Bytes.Require(hair.Error == 0 && iris.Error == 0 && hair.X == 188 && hair.Y == 29 && hair.Brightness == 125 &&
                    iris.X == 112 && iris.Y == 29 && iris.Brightness == 125, "Exact blue mapping changed.");
                SaveDocument save = new SaveDocument(savePath, keys);
                SaveDocument untouched = new SaveDocument(savePath, keys);
                byte[] updated = save.WithColor(true, 3, iris);
                string temp = Path.Combine(Path.GetTempPath(), "aot3-color-selftest-" + Guid.NewGuid().ToString("N") + ".bin");
                try
                {
                    File.WriteAllBytes(temp, updated);
                    SaveDocument check = new SaveDocument(temp, keys);
                    Dictionary<string, object> s = check.Swatches(true)[3];
                    Bytes.Require(Convert.ToInt32(s["pickerPosX"]) == 112 && Convert.ToInt32(s["pickerPosY"]) == 29 &&
                        Convert.ToInt32(s["brightness"]) == 125 && Convert.ToBoolean(s["isSetColor"]), "Saved swatch mismatch.");
                    foreach (KeyValuePair<string, object> field in untouched.Swatches(true)[3]) s[field.Key] = field.Value;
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
        string ArcPath { get { return Path.Combine(Path.GetDirectoryName(exeBox.Text), "asset", "archive", "data3.arc"); } }
        public EditorForm()
        {
            Text = "AOT3 Color Editor"; ClientSize = new Size(770, 480); FormBorderStyle = FormBorderStyle.FixedDialog;
            MaximizeBox = false; StartPosition = FormStartPosition.CenterScreen;
            Font = new Font("Segoe UI", 9F);
            AddLabel("AOT3.exe", 16, 18, 110);
            exeBox = AddText(130, 15, 525, @"C:\Program Files (x86)\Steam\steamapps\common\AOT3\AOT3.exe");
            AddButton("Browse", 665, 14, 88, delegate { BrowseExe(); });
            AddLabel("Save appearance", 16, 58, 110);
            saveBox = AddText(130, 55, 525, FindSave());
            AddButton("Browse", 665, 54, 88, delegate { BrowseSave(); });
            AddButton("Load save and palettes", 130, 94, 190, delegate { LoadFiles(); });
            AddButton("Unlock full hair colors", 330, 94, 196, delegate { PatchHair(); });
            AddLabel("Color", 16, 150, 100);
            category = new ComboBox { Left = 130, Top = 146, Width = 160, DropDownStyle = ComboBoxStyle.DropDownList };
            category.Items.AddRange(new object[] { "Hair / eyebrows", "Irises" }); category.SelectedIndex = 0;
            category.SelectedIndexChanged += delegate { RefreshSwatches(); }; Controls.Add(category);
            AddLabel("Custom swatches", 16, 192, 110);
            swatchList = new ListBox { Left = 130, Top = 190, Width = 310, Height = 220, Font = new Font("Consolas", 10F) };
            swatchList.SelectedIndexChanged += delegate { SelectSwatch(); }; Controls.Add(swatchList);
            AddLabel("Hex color", 470, 192, 90);
            hexBox = AddText(555, 189, 145, "#314A7DFF");
            preview = new Panel { Left = 707, Top = 189, Width = 46, Height = 26, BorderStyle = BorderStyle.FixedSingle,
                BackColor = Color.FromArgb(49, 74, 125) }; Controls.Add(preview);
            hexBox.TextChanged += delegate { try { preview.BackColor = Colors.Parse(hexBox.Text); } catch { } };
            AddButton("Set selected swatch", 470, 235, 230, delegate { SetColor(); });
            AddLabel("Choose the swatch in game after editing, then save your character.", 470, 285, 280);
            status = AddLabel("Load an appearance save to begin.", 16, 434, 738);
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
        static string FindSave()
        {
            string root = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "KoeiTecmo", "AOT3");
            try
            {
                if (Directory.Exists(root))
                {
                    string[] paths = Directory.GetFiles(root, "00000021.bin", SearchOption.AllDirectories);
                    string manual = paths.FirstOrDefault(x => Path.GetFileName(Path.GetDirectoryName(x)).StartsWith("SAVEDATA", StringComparison.OrdinalIgnoreCase));
                    return manual ?? paths.FirstOrDefault() ?? "";
                }
            }
            catch { }
            return "";
        }
        void BrowseExe()
        {
            using (OpenFileDialog d = new OpenFileDialog { Filter = "AOT3 executable|AOT3.exe", FileName = "AOT3.exe" })
                if (d.ShowDialog(this) == DialogResult.OK) exeBox.Text = d.FileName;
        }
        void BrowseSave()
        {
            using (OpenFileDialog d = new OpenFileDialog { Filter = "AOT3 appearance save|00000021.bin|All files|*.*", FileName = "00000021.bin" })
                if (d.ShowDialog(this) == DialogResult.OK) saveBox.Text = d.FileName;
        }
        bool ClosedGame()
        {
            if (Process.GetProcessesByName("AOT3").Length == 0) return true;
            MessageBox.Show(this, "Fully exit AOT3 before changing a save or archive. Save your character first.", "AOT3 is running");
            return false;
        }
        void LoadFiles()
        {
            try
            {
                if (arc != null) { arc.Dispose(); arc = null; }
                keys = new GameKeys(exeBox.Text);
                arc = new ArcPalette(ArcPath, keys);
                save = new SaveDocument(saveBox.Text, keys);
                RefreshSwatches();
                status.Text = "Loaded. Full hair colors: " + (arc.HairUnlocked ? "unlocked" : "locked") + ".";
            }
            catch (Exception ex) { save = null; ShowError(ex); }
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
                if (Convert.ToBoolean(save.Swatches(iris)[slot]["isSetColor"]) &&
                    MessageBox.Show(this, "Replace custom swatch " + (slot + 1) + "? The previous color remains in the automatic backup.",
                        "Replace swatch", MessageBoxButtons.YesNo, MessageBoxIcon.Question) != DialogResult.Yes) return;
                byte[] edited = save.WithColor(iris, slot, match);
                string backup = SafeWrite.Install(saveBox.Text, edited, iris ? "iris" : "hair");
                save = new SaveDocument(saveBox.Text, keys);
                RefreshSwatches(); swatchList.SelectedIndex = slot;
                status.Text = "Saved slot " + (slot + 1) + " as " + Colors.Hex(match.Actual) + ". Backup: " + backup;
                if (match.Error > 0)
                    MessageBox.Show(this, "The picker quantized your color to " + Colors.Hex(match.Actual) +
                        ". The save was updated and backed up.", "Nearest available color");
            }
            catch (Exception ex)
            {
                try { if (keys != null && File.Exists(saveBox.Text)) { save = new SaveDocument(saveBox.Text, keys); RefreshSwatches(); } }
                catch { }
                ShowError(ex);
            }
        }
        void PatchHair()
        {
            try
            {
                if (arc == null) throw new InvalidOperationException("Load AOT3.exe and its palettes first.");
                if (!ClosedGame()) return;
                if (arc.HairUnlocked) { status.Text = "Full hair colors are already unlocked."; return; }
                byte[] edited = arc.PatchedHairArchive();
                string backup = SafeWrite.Install(ArcPath, edited, "data3");
                arc.Dispose(); arc = new ArcPalette(ArcPath, keys);
                Bytes.Require(arc.HairUnlocked, "Hair palette patch did not persist.");
                RefreshSwatches();
                status.Text = "Full hair colors unlocked. Archive backup: " + backup;
                MessageBox.Show(this, "Full hair colors are unlocked. Restart AOT3 to use them. The on-screen gradient may still look warm, but vivid colors can be selected.",
                    "Hair picker patched");
            }
            catch (Exception ex) { ShowError(ex); }
        }
        void ShowError(Exception ex)
        {
            status.Text = "Error: " + ex.Message;
            MessageBox.Show(this, ex.Message + "\n\nNo game file was intentionally changed after this error. If archive access was denied, run this tool as administrator for the one-time hair patch.",
                "AOT3 Color Editor", MessageBoxButtons.OK, MessageBoxIcon.Error);
        }
        protected override void OnFormClosed(FormClosedEventArgs e) { if (arc != null) arc.Dispose(); base.OnFormClosed(e); }
    }
}
