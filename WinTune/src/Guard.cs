using System;
using System.IO;
using System.Collections.Generic;

namespace WinTune
{
    /// <summary>
    /// 删除前的最后一道闸：路径必须在已知白名单内，且不得落在系统关键目录上。
    /// 任何绕过这里的删除调用都视为缺陷。
    /// </summary>
    public static class Guard
    {
        private static readonly List<string> Forbidden = new List<string>();

        static Guard()
        {
            string win = Environment.GetFolderPath(Environment.SpecialFolder.Windows);
            string up = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);

            Forbidden.Add(Norm(win));
            Forbidden.Add(Norm(Path.Combine(win, "System32")));
            Forbidden.Add(Norm(Path.Combine(win, "SysWOW64")));
            Forbidden.Add(Norm(Path.Combine(win, "WinSxS")));
            Forbidden.Add(Norm(Path.Combine(win, "Fonts")));
            Forbidden.Add(Norm(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles)));
            Forbidden.Add(Norm(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86)));
            Forbidden.Add(Norm(Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData)));
            Forbidden.Add(Norm(up));
            Forbidden.Add(Norm(Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments)));
            Forbidden.Add(Norm(Environment.GetFolderPath(Environment.SpecialFolder.Desktop)));
            Forbidden.Add(Norm(Environment.GetFolderPath(Environment.SpecialFolder.MyPictures)));
            Forbidden.Add(Norm(Environment.GetFolderPath(Environment.SpecialFolder.MyMusic)));
            Forbidden.Add(Norm(Environment.GetFolderPath(Environment.SpecialFolder.MyVideos)));
        }

        /// <summary>统一成不带尾部反斜杠的大写全路径，便于前缀比较。</summary>
        public static string Norm(string path)
        {
            if (path == null) return "";
            string p = path.Trim().Trim('"');
            try { p = Path.GetFullPath(p); } catch { }
            p = p.TrimEnd('\\');
            return p.ToUpperInvariant();
        }

        /// <summary>path 是否等于 root 或其子路径。</summary>
        public static bool IsUnder(string path, string root)
        {
            string p = Norm(path);
            string r = Norm(root);
            if (p.Length == 0 || r.Length == 0) return false;
            if (p == r) return true;
            return p.StartsWith(r + "\\", StringComparison.Ordinal);
        }

        /// <summary>path 是否恰好是某个禁区本身（不允许把整棵系统目录当清理目标）。</summary>
        public static bool IsForbiddenItself(string path)
        {
            string p = Norm(path);
            foreach (string f in Forbidden)
            {
                if (p == f) return true;
            }
            return false;
        }

        /// <summary>path 是否落在禁区内部（这类路径一律不允许删除）。</summary>
        public static bool IsInsideForbidden(string path)
        {
            string p = Norm(path);
            foreach (string f in Forbidden)
            {
                if (p != f && p.StartsWith(f + "\\", StringComparison.Ordinal)) return true;
            }
            return false;
        }

        public static bool IsReparsePoint(string path)
        {
            try
            {
                FileAttributes a = File.GetAttributes(path);
                return (a & FileAttributes.ReparsePoint) == FileAttributes.ReparsePoint;
            }
            catch { return false; }
        }

        /* ---- 重解析点目标解析：判断联接点/符号链接到底指向哪里 ---- */

        private const uint FILE_FLAG_BACKUP_SEMANTICS = 0x02000000;
        private const uint FILE_FLAG_OPEN_REPARSE_POINT = 0x00200000;
        private const uint GENERIC_READ = 0x80000000;
        private const uint FILE_SHARE_ALL = 7;
        private const uint FSCTL_GET_REPARSE_POINT = 0x000900A8;
        private const uint OPEN_EXISTING = 3;
        private const int IO_REPARSE_TAG_MOUNT_POINT = unchecked((int)0xA0000003);
        private const int IO_REPARSE_TAG_SYMLINK = unchecked((int)0xA000000C);

        [System.Runtime.InteropServices.DllImport("kernel32.dll", SetLastError = true, CharSet = System.Runtime.InteropServices.CharSet.Unicode)]
        private static extern IntPtr CreateFile(string name, uint access, uint share, IntPtr sec,
            uint disp, uint flags, IntPtr tmpl);
        [System.Runtime.InteropServices.DllImport("kernel32.dll", SetLastError = true)]
        private static extern bool DeviceIoControl(IntPtr h, uint code, IntPtr inBuf, uint inSize,
            IntPtr outBuf, uint outSize, out uint ret, IntPtr overlapped);
        [System.Runtime.InteropServices.DllImport("kernel32.dll")]
        private static extern bool CloseHandle(IntPtr h);

        /// <summary>读取联接点/符号链接的目标；不是重解析点或读不到时返回空串。</summary>
        public static string ReparseTarget(string path)
        {
            if (!IsReparsePoint(path)) return "";
            /* 必须带 FILE_FLAG_OPEN_REPARSE_POINT：否则 CreateFile 会顺链接开到目标目录，
               拿到的重解析信息是目标那边的（通常没有），FSCTL 就失败读不到路径。 */
            IntPtr h = CreateFile(path, GENERIC_READ, FILE_SHARE_ALL, IntPtr.Zero, OPEN_EXISTING,
                FILE_FLAG_BACKUP_SEMANTICS | FILE_FLAG_OPEN_REPARSE_POINT, IntPtr.Zero);
            if (h == new IntPtr(-1)) return "";
            IntPtr buf = System.Runtime.InteropServices.Marshal.AllocHGlobal(16384);
            try
            {
                uint ret;
                if (!DeviceIoControl(h, FSCTL_GET_REPARSE_POINT, IntPtr.Zero, 0, buf, 16384, out ret, IntPtr.Zero))
                    return "";
                int tag = System.Runtime.InteropServices.Marshal.ReadInt32(buf);
                if (tag != IO_REPARSE_TAG_MOUNT_POINT && tag != IO_REPARSE_TAG_SYMLINK) return "";
                int off = (int)System.Runtime.InteropServices.Marshal.ReadInt16(buf, 8);
                int len = (int)System.Runtime.InteropServices.Marshal.ReadInt16(buf, 10);
                if (len <= 0) return "";
                string s = System.Runtime.InteropServices.Marshal.PtrToStringUni(
                    new IntPtr(buf.ToInt64() + 16 + off), len / 2);
                if (s == null) return "";
                if (s.StartsWith(@"\??\")) s = s.Substring(4);
                return s;
            }
            catch { return ""; }
            finally
            {
                System.Runtime.InteropServices.Marshal.FreeHGlobal(buf);
                CloseHandle(h);
            }
        }

        /// <summary>
        /// 从 path 逐级往上查到 root（含 root）看有没有联接点/符号链接，
        /// 且其目标落在清理范围之外。返回首个阻塞说明；没有问题时返回空串。
        /// 这是 1.5.55 的防线：路径字符串看着在 Temp 里，实际是 C:\Windows\System32 的联接点，
        /// 只看目标自身是不是重解析点拦不住这种。
        /// </summary>
        public static string ReparseBlocker(string path, string root)
        {
            string cur = Norm(path);
            string stop = Norm(root);
            for (int i = 0; i < 64; i++)
            {
                if (cur.Length <= 3) break;
                /* 清理根自己是被系统重定向过去的情况（Temp 挪到别的盘）属正常配置，不拦；
                   要拦的是根目录“下面”突然冒出来的链接。 */
                if (stop.Length > 0 && cur == stop) break;
                if (IsReparsePoint(cur))
                {
                    string t = ReparseTarget(cur);
                    if (t.Length == 0) return cur + " 是重解析点，但读不到它的目标";
                    if (stop.Length > 0 && !IsUnder(t, stop) && !IsUnder(stop, t))
                        return cur + " 指向 " + t + "，已超出清理范围";
                }
                if (stop.Length > 0 && cur == stop) break;
                int cut = cur.LastIndexOf('\\');
                if (cut <= 2) break;
                cur = cur.Substring(0, cut);
            }
            return "";
        }

        /// <summary>
        /// 最终判定：必须落在某个允许根之下、不得是该根本身（根本身不删，只清内容）、
        /// 不得是禁区、不得是重解析点。
        /// </summary>
        public static bool CanDelete(string path, IEnumerable<string> allowRoots, out string reason)
        {
            return CanDelete(path, allowRoots, false, out reason);
        }

        /// <summary>
        /// allowSelf=true 时允许删除"恰好等于某个允许根"的目标（用于 Windows.old、
        /// 已确认卸载的软件残留目录这类必须整目录删的项）；默认不允许，只清根本身的内容。
        /// </summary>
        public static bool CanDelete(string path, IEnumerable<string> allowRoots, bool allowSelf, out string reason)
        {
            reason = "";
            string p = Norm(path);
            if (p.Length == 0) { reason = "路径为空"; return false; }
            if (p.Length <= 3) { reason = "拒绝操作盘符根目录"; return false; }
            if (IsForbiddenItself(p)) { reason = "目标是系统关键目录"; return false; }

            // 授权完全由白名单决定；白名单根本身若过宽（盘符、Windows、用户根）则不作为授权依据
            bool allowed = false;
            string rootHit = "";
            foreach (string root in allowRoots)
            {
                string nr = Norm(root);
                if (nr.Length == 0 || nr.Length <= 3) continue;
                if (IsForbiddenItself(nr)) continue;
                if (Depth(nr) < 2) continue;

                if (p == nr)
                {
                    if (!allowSelf) { reason = "目标是清理根目录本身，拒绝整目录删除"; return false; }
                    allowed = true; rootHit = nr; break;
                }
                if (IsUnder(p, nr)) { allowed = true; rootHit = nr; break; }
            }
            if (!allowed) { reason = "路径不在允许的清理范围内"; return false; }

            string block = ReparseBlocker(p, rootHit);
            if (block.Length > 0) { reason = block; return false; }
            return true;
        }

        /// <summary>路径深度：C:\a\b = 3。</summary>
        private static int Depth(string normalized)
        {
            if (normalized.Length == 0) return 0;
            int n = 1;
            for (int i = 0; i < normalized.Length; i++) if (normalized[i] == '\\') n++;
            return n;
        }

        /// <summary>目录是否为空（判断外壳目录能不能整个删）。</summary>
        public static bool IsEmptyDir(string path)
        {
            try
            {
                DirectoryInfo d = new DirectoryInfo(path);
                return d.GetFileSystemInfos().Length == 0;
            }
            catch { return false; }
        }

        public static bool Exists(string path)
        {
            try { return Directory.Exists(path) || File.Exists(path); } catch { return false; }
        }

        /// <summary>把路径规整成可展示形式（保留原始大小写）。</summary>
        public static string Display(string path)
        {
            return path;
        }
    }
}