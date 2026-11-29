using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.Serialization;
using System.Runtime.Serialization.Json;
using System.Security.Cryptography;
using System.Text.RegularExpressions;
using System.Threading;

namespace HmkParts
{
    [DataContract]
    internal sealed class Piece
    {
        [DataMember] public string file;
        [DataMember] public string sha256;
        [DataMember] public long bytes;
    }

    [DataContract]
    internal sealed class Catalog
    {
        [DataMember] public string format = "hmk-parts-v1";
        [DataMember] public string original;
        [DataMember] public string prefix;
        [DataMember] public string mode;
        [DataMember] public long maxBytes;
        [DataMember] public long bytes;
        [DataMember] public string sha256;
        [DataMember] public List<Piece> parts = new List<Piece>();

        public static Catalog Read(string path)
        {
            Catalog data;
            using (var input = File.OpenRead(path))
                data = (Catalog)new DataContractJsonSerializer(typeof(Catalog)).ReadObject(input);
            if (data == null || data.format != "hmk-parts-v1" || data.parts == null ||
                !Storage.ValidName(data.original) || !Storage.ValidPrefix(data.prefix) ||
                (data.mode != "fixed" && data.mode != "gear-v1") ||
                data.maxBytes < 1 || data.maxBytes > Storage.Limit || !Storage.IsDigest(data.sha256))
                throw new InvalidDataException("Bản kê không hợp lệ.");
            long sum = 0;
            foreach (var part in data.parts)
            {
                if (part == null || !Storage.IsDigest(part.sha256) || part.file != Storage.PartName(data.prefix, part.sha256)
                    || part.bytes < 1 || part.bytes > data.maxBytes)
                    throw new InvalidDataException("Thông tin phần trong bản kê không hợp lệ.");
                sum = checked(sum + part.bytes);
            }
            if (sum != data.bytes) throw new InvalidDataException("Sai tổng dung lượng trong bản kê.");
            return data;
        }

        public bool Equivalent(Catalog other)
        {
            // With the same mode, limit and bytes the boundaries and hashes are deterministic.
            return other != null && original == other.original && prefix == other.prefix &&
                mode == other.mode && maxBytes == other.maxBytes && sha256 == other.sha256 &&
                bytes == other.bytes && parts.Select(p => p.sha256).SequenceEqual(other.parts.Select(p => p.sha256));
        }
    }

    internal sealed class Work
    {
        readonly CancellationToken token;
        readonly Action<long,long> report;
        public Work(CancellationToken token, Action<long,long> report)
        { this.token = token; this.report = report; }
        public void Check() { token.ThrowIfCancellationRequested(); }
        public void Progress(long done, long total) { Check(); if (report != null) report(done, total); }
    }

    internal static class Storage
    {
        public const long MB = 1000000;
        public const long Limit = 4096 * MB;
        const int BufferSize = 128 * 1024;
        static readonly byte[] Empty = new byte[0];
        static readonly Regex Digest = new Regex("^[a-f0-9]{64}\\z", RegexOptions.CultureInvariant);
        static readonly Regex Devices = new Regex(@"^(CON|PRN|AUX|NUL|CONIN\$|CONOUT\$|COM[0-9¹²³]|LPT[0-9¹²³])\s*(\.|$)",
            RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
        static readonly ulong[] Gear = GearTable();

        public static bool IsDigest(string value) { return value != null && Digest.IsMatch(value); }
        public static bool ValidName(string name)
        {
            return !String.IsNullOrWhiteSpace(name) && name.Length <= 255 &&
                name.Trim() == name && !name.EndsWith(".", StringComparison.Ordinal) &&
                !name.Any(c => c < 32 || "<>:\"/\\|?*".Contains(c)) && !Devices.IsMatch(name);
        }
        public static bool ValidPrefix(string name) { return ValidName(name) && name.Length <= 64; }
        public static string PartName(string prefix, string digest) { return prefix + "-" + digest + ".part"; }
        public static string Current(string dir, string prefix) { return Path.Combine(dir, prefix + ".hmk.json"); }
        static string Previous(string dir, string prefix) { return Path.Combine(dir, prefix + ".hmk.previous.json"); }
        static string Temp(string dir) { return Path.Combine(dir, ".hmk-" + Guid.NewGuid().ToString("N") + ".tmp"); }
        static FileStream Lock(string dir, string prefix)
        {
            return new FileStream(Path.Combine(dir, prefix + ".hmk.lock"), FileMode.CreateNew, FileAccess.ReadWrite,
                FileShare.None, 4096, FileOptions.DeleteOnClose);
        }
        static bool SamePath(string left, string right)
        {
            return String.Equals(Path.GetFullPath(left).TrimEnd(Path.DirectorySeparatorChar),
                Path.GetFullPath(right).TrimEnd(Path.DirectorySeparatorChar), StringComparison.OrdinalIgnoreCase);
        }
        static void Commit(string tmp, string dest, string backup)
        {
            if (File.Exists(dest)) File.Replace(tmp, dest, backup);
            else File.Move(tmp, dest);
        }
        static void Save(Catalog data, string dst, string backup)
        {
            string tmp = Temp(Path.GetDirectoryName(dst));
            try
            {
                using (var output = new FileStream(tmp, FileMode.CreateNew, FileAccess.Write, FileShare.None))
                    new DataContractJsonSerializer(typeof(Catalog)).WriteObject(output, data);
                Commit(tmp, dst, backup);
            }
            finally { File.Delete(tmp); }
        }
        static string Hex(byte[] hash) { return BitConverter.ToString(hash).Replace("-", "").ToLowerInvariant(); }
        static string Finish(HashAlgorithm hash)
        { hash.TransformFinalBlock(Empty, 0, 0); return Hex(hash.Hash); }
        static ulong[] GearTable()
        {
            var table = new ulong[256];
            ulong x = 0x243f6a8885a308d3UL;
            for (int i = 0; i < table.Length; i++)
            {
                x ^= x >> 12; x ^= x << 25; x ^= x >> 27;
                table[i] = unchecked(x * 2685821657736338717UL);
            }
            return table;
        }

        // Start looking for content-defined anchors after 1/4 of the limit.
        // Re-aligning on content allows later pieces to survive an insertion or deletion.
        static int Segment(byte[] buffer, int start, int end, long used, long cap, ulong mask, bool fixedSize, ref ulong rolling)
        {
            int count = (int)Math.Min(end - start, cap - used);
            if (fixedSize) return count;
            int skip = (int)Math.Min(count, Math.Max(0, cap / 4 - used));
            for (int n = skip; n < count; n++)
            {
                rolling = unchecked((rolling << 1) + Gear[buffer[start + n]]);
                if ((rolling & mask) == 0) return n + 1;
            }
            return count;
        }

        // Read at most one buffer at a time, optionally combining a copy and two digest checks.
        static string Transfer(Stream input, Stream output, long count, HashAlgorithm whole,
            byte[] buffer, Work work, Action<int> advance)
        {
            using (var hash = SHA256.Create())
            {
                while (count > 0)
                {
                    work.Check();
                    int n = input.Read(buffer, 0, (int)Math.Min(count, buffer.Length));
                    if (n == 0) throw new EndOfStreamException("Tệp kết thúc sớm.");
                    hash.TransformBlock(buffer, 0, n, buffer, 0);
                    if (whole != null) whole.TransformBlock(buffer, 0, n, buffer, 0);
                    if (output != null) output.Write(buffer, 0, n);
                    if (advance != null) advance(n);
                    count -= n;
                }
                return Finish(hash);
            }
        }

        static void StorePiece(FileStream source, long offset, Piece piece, string dir, byte[] buffer, Work work)
        {
            string dest = Path.Combine(dir, piece.file);
            if (File.Exists(dest))
                using (var existing = File.OpenRead(dest))
                    if (existing.Length == piece.bytes && Transfer(existing, null, piece.bytes, null, buffer, work, null) == piece.sha256)
                        return;
            string tmp = Temp(dir);
            try
            {
                source.Position = offset;
                using (var output = new FileStream(tmp, FileMode.CreateNew, FileAccess.Write, FileShare.None))
                    if (Transfer(source, output, piece.bytes, null, buffer, work, null) != piece.sha256)
                        throw new InvalidDataException("Dữ liệu nguồn đã thay đổi trong lúc đọc.");
                Commit(tmp, dest, null);
            }
            finally { File.Delete(tmp); }
        }

        public static Catalog Split(string sourcePath, string folder, string prefix, long cap, bool fixedSize, Work work)
        {
            if (!ValidPrefix(prefix)) throw new ArgumentException("Tên các phần phải hợp lệ trên Windows và dài tối đa 64 ký tự.");
            if (cap < 1 || cap > Limit) throw new ArgumentException("Dung lượng mỗi phần vượt giới hạn.");
            string dir = Directory.CreateDirectory(folder).FullName, target = Current(dir, prefix);
            string original = Path.GetFileName(sourcePath);
            if (!ValidName(original)) throw new ArgumentException("Tên tệp nguồn không hợp lệ.");
            if (SamePath(Path.GetDirectoryName(Path.GetFullPath(sourcePath)), dir) &&
                (SamePath(sourcePath, target) || SamePath(sourcePath, Previous(dir,prefix)) ||
                 SamePath(sourcePath, Path.Combine(dir,prefix + ".hmk.lock")) ||
                 (original.StartsWith(prefix + "-",StringComparison.OrdinalIgnoreCase) && original.EndsWith(".part",StringComparison.OrdinalIgnoreCase))))
                throw new IOException("Hãy chọn tệp nguồn bên ngoài bộ phần đang tạo.");
            using (Lock(dir, prefix))
            using (var input = File.OpenRead(sourcePath))
            using (var copy = File.OpenRead(sourcePath))
            using (var whole = SHA256.Create())
            using (var hash = SHA256.Create())
            {
                var previous = File.Exists(target) ? Catalog.Read(target) : null;
                if (previous != null && previous.prefix != prefix) throw new IOException("Thư mục đã có bộ khác tên trùng nhau.");
                string backup = Previous(dir,prefix);
                if (File.Exists(backup) && Catalog.Read(backup).prefix != prefix) throw new IOException("Bản kê trước thuộc bộ khác.");
                var data = new Catalog { original = original, prefix = prefix, bytes = input.Length,
                    mode = fixedSize ? "fixed" : "gear-v1", maxBytes = cap };
                var scan = new byte[BufferSize]; var scratch = new byte[BufferSize];
                var verified = new HashSet<string>(StringComparer.Ordinal);
                ulong targetInterval = 1;
                while (targetInterval < (ulong)Math.Max(1, cap / 4)) targetInterval <<= 1;
                ulong rolling = 0, mask = targetInterval - 1;
                long done = 0, used = 0;
                int read;
                while ((read = input.Read(scan, 0, scan.Length)) > 0)
                {
                    work.Check();
                    whole.TransformBlock(scan, 0, read, scan, 0);
                    int start = 0;
                    while (start < read)
                    {
                        int count = Segment(scan,start,read,used,cap,mask,fixedSize,ref rolling);
                        hash.TransformBlock(scan,start,count,scan,start);
                        start += count; done += count; used += count;
                        bool anchor = !fixedSize && used > cap / 4 && (rolling & mask) == 0;
                        if (used == cap || anchor || done == data.bytes)
                        {
                            string digest = Finish(hash);
                            var piece = new Piece { bytes = used, sha256 = digest, file = PartName(prefix, digest) };
                            if (verified.Add(digest)) StorePiece(copy,done-used,piece,dir,scratch,work);
                            data.parts.Add(piece);
                            hash.Initialize(); used = 0; rolling = 0;
                        }
                    }
                    work.Progress(done,data.bytes);
                }
                data.sha256 = Finish(whole);
                if (done != data.bytes || used != 0) throw new IOException("Dung lượng tệp nguồn đã thay đổi.");
                work.Check();
                if (!data.Equivalent(previous)) Save(data,target,previous == null ? null : backup);
                return data;
            }
        }

        public static void Join(string manifest, string destination, bool replaceExisting, Work work)
        {
            var data = Catalog.Read(manifest);
            string dir = Path.GetDirectoryName(Path.GetFullPath(manifest));
            string dest = Path.GetFullPath(destination);
            if (SamePath(dest,manifest) || SamePath(dest,Current(dir,data.prefix)) || SamePath(dest,Previous(dir,data.prefix)) ||
                SamePath(dest,Path.Combine(dir,data.prefix+".hmk.lock")) || data.parts.Any(p => SamePath(dest,Path.Combine(dir,p.file))))
                throw new IOException("Hãy lưu tệp ghép ngoài các tệp thuộc bộ chia.");
            if (File.Exists(dest) && !replaceExisting) throw new IOException("Tệp đích đã tồn tại.");
            string tmp = Temp(Path.GetDirectoryName(dest));
            try
            {
                var buffer = new byte[BufferSize]; long done = 0;
                using (var whole = SHA256.Create())
                using (var output = new FileStream(tmp,FileMode.CreateNew,FileAccess.Write,FileShare.None))
                {
                    foreach (var part in data.parts)
                    {
                        string path = Path.Combine(dir,part.file);
                        if (!File.Exists(path)) throw new FileNotFoundException("Thiếu phần " + part.file);
                        using (var input = File.OpenRead(path))
                            if (input.Length != part.bytes || Transfer(input,output,part.bytes,whole,buffer,work,
                                n => { done += n; work.Progress(done,data.bytes); }) != part.sha256)
                                throw new InvalidDataException("Phần sai dữ liệu: " + part.file);
                    }
                    if (Finish(whole) != data.sha256) throw new InvalidDataException("Mã SHA-256 của tệp ghép không khớp.");
                }
                work.Check();
                if (replaceExisting) Commit(tmp,dest,null); else File.Move(tmp,dest);
            }
            finally { File.Delete(tmp); }
        }

        public static int Export(string manifest, string folder, bool full, Work work)
        {
            string current = Path.GetFullPath(manifest), src = Path.GetDirectoryName(current);
            string dest = Directory.CreateDirectory(folder).FullName;
            if (SamePath(src,dest)) throw new IOException("Hãy chọn thư mục gửi riêng.");
            var beforeLock = Catalog.Read(current);
            using (Lock(src,beforeLock.prefix))
            using (Lock(dest,beforeLock.prefix))
            {
                var data = Catalog.Read(current);
                if (!SamePath(current,Current(src,data.prefix)) || data.prefix != beforeLock.prefix)
                    throw new IOException("Hãy chọn bản kê hiện tại của bộ chia.");
                if (Directory.EnumerateFileSystemEntries(dest).Any(entry => !SamePath(entry,Path.Combine(dest,data.prefix+".hmk.lock"))))
                    throw new IOException("Hãy chọn thư mục trống để gói gửi chỉ chứa đúng các phần cần thiết.");
                string previous = Previous(src,data.prefix);
                var known = !full && File.Exists(previous) ? new HashSet<string>(Catalog.Read(previous).parts.Select(p => p.sha256)) : new HashSet<string>();
                var send = data.parts.Where(p => known.Add(p.sha256)).ToList();
                long total = send.Sum(p => p.bytes), done = 0;
                var buffer = new byte[BufferSize];
                var added = new List<string>();
                try
                {
                    foreach (var part in send)
                    {
                        using (var input = File.OpenRead(Path.Combine(src,part.file)))
                        {
                            if (input.Length != part.bytes) throw new InvalidDataException("Sai dung lượng phần " + part.file);
                            StorePiece(input,0,part,dest,buffer,work);
                        }
                        added.Add(Path.Combine(dest,part.file));
                        done += part.bytes; work.Progress(done,total);
                    }
                    work.Check(); Save(data,Current(dest,data.prefix),null);
                    return send.Count;
                }
                catch { foreach (string path in added) File.Delete(path); throw; }
            }
        }
    }
}
