using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Diagnostics.Eventing.Reader;
using System.IO;
using System.Text;
using System.Text.RegularExpressions;
using Microsoft.Win32;

namespace WinTune
{
    /// <summary>
    /// 开机启动项。判定与开关方式沿用系统自己的机制：不动 Run 里的值，
    /// 只写 Explorer\StartupApproved 下的二进制标记（第 1 字节 02/06 为已禁用），
    /// 所以关掉再打开能 100% 复原，也不会误删程序写的启动命令。
    /// </summary>
    public static class Startup
    {
        private const string ApprRun    = @"SOFTWARE\Microsoft\Windows\CurrentVersion\Explorer\StartupApproved\Run";
        private const string ApprRun32  = @"SOFTWARE\Microsoft\Windows\CurrentVersion\Explorer\StartupApproved\Run32";
        private const string ApprFolder = @"SOFTWARE\Microsoft\Windows\CurrentVersion\Explorer\StartupApproved\StartupFolder";
        private const string RunPath    = @"SOFTWARE\Microsoft\Windows\CurrentVersion\Run";

        public class Item
        {
            public string Id = "";
            public string Name = "";
            public string Cmd = "";
            public string Scope = "";    // user / machine
            public string Kind = "";     // run / folder
            public string Source = "";   // 注册表 / 启动文件夹
            public bool Enabled = true;
            public bool Admin = false;
        }

        /* ---------- id 编解码：把 hive/view/kind/name 压成一个可回传的串 ---------- */

        private static string MakeId(string hive, int view, string kind, string name)
        {
            string raw = hive + "\u0001" + view + "\u0001" + kind + "\u0001" + name;
            return Convert.ToBase64String(Encoding.UTF8.GetBytes(raw));
        }

        private static bool ParseId(string id, out string hive, out int view, out string kind, out string name)
        {
            hive = ""; view = 64; kind = ""; name = "";
            try
            {
                string raw = Encoding.UTF8.GetString(Convert.FromBase64String(id));
                string[] p = raw.Split('\u0001');
                if (p.Length != 4) return false;
                hive = p[0]; kind = p[2]; name = p[3];
                int.TryParse(p[1], out view);
                if (hive != "HKLM" && hive != "HKCU") return false;
                if (kind != "run" && kind != "folder") return false;
                if (name.Length == 0) return false;
                return true;
            }
            catch { return false; }
        }

        /* ---------- 枚举 ---------- */

        private static RegistryKey Base(string hive, int view)
        {
            return RegistryKey.OpenBaseKey(
                hive == "HKLM" ? RegistryHive.LocalMachine : RegistryHive.CurrentUser,
                view == 32 ? RegistryView.Registry32 : RegistryView.Registry64);
        }

        private static bool IsDisabled(string hive, int view, string kind, string name)
        {
            string path = kind == "folder" ? ApprFolder : (view == 32 ? ApprRun32 : ApprRun);
            try
            {
                using (RegistryKey k = Base(hive, view).OpenSubKey(path))
                {
                    if (k == null) return false;
                    byte[] b = k.GetValue(name) as byte[];
                    if (b == null || b.Length == 0) return false;
                    return b[0] == 2 || b[0] == 6;
                }
            }
            catch { return false; }
        }

        public static List<Item> Collect()
        {
            List<Item> list = new List<Item>();
            HashSet<string> seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

            string[] hives = new string[] { "HKLM", "HKCU" };
            int[] views = new int[] { 64, 32 };

            foreach (string hive in hives)
            {
                foreach (int view in views)
                {
                    /* 32 位视图在 64 位系统上会看到同一份 Run 的另一半，名字重复就跳过 */
                    try
                    {
                        using (RegistryKey k = Base(hive, view).OpenSubKey(RunPath))
                        {
                            if (k == null) continue;
                            foreach (string name in k.GetValueNames())
                            {
                                if (name.Length == 0) continue;
                                string key = hive + "|" + name;
                                if (seen.Contains(key)) continue;
                                seen.Add(key);

                                Item it = new Item();
                                it.Id = MakeId(hive, view, "run", name);
                                it.Name = name;
                                it.Cmd = Convert.ToString(k.GetValue(name, ""));
                                it.Scope = hive == "HKCU" ? "user" : "machine";
                                it.Kind = "run";
                                it.Source = "注册表";
                                it.Enabled = !IsDisabled(hive, view, "run", name);
                                it.Admin = hive == "HKLM";
                                list.Add(it);
                            }
                        }
                    }
                    catch { }
                }
            }

            /* 启动文件夹：用户级与公用级各一个，任务管理器也把这里的项记在 StartupApproved */
            AddFolder(list, seen, "HKCU", Environment.GetFolderPath(Environment.SpecialFolder.Startup), "user");
            AddFolder(list, seen, "HKLM", Environment.GetFolderPath(Environment.SpecialFolder.CommonStartup), "machine");

            list.Sort(delegate (Item a, Item b)
            {
                if (a.Enabled != b.Enabled) return a.Enabled ? -1 : 1;
                return string.Compare(a.Name, b.Name, StringComparison.OrdinalIgnoreCase);
            });
            return list;
        }

        private static void AddFolder(List<Item> list, HashSet<string> seen, string hive, string dir, string scope)
        {
            try
            {
                if (dir.Length == 0 || !Directory.Exists(dir)) return;
                foreach (string f in Directory.GetFiles(dir))
                {
                    string ext = Path.GetExtension(f);
                    if (ext != ".lnk" && ext != ".url" && ext != ".exe" && ext != ".bat") continue;
                    string name = Path.GetFileName(f);
                    string key = hive + "|folder|" + name;
                    if (seen.Contains(key)) continue;
                    seen.Add(key);

                    Item it = new Item();
                    it.Id = MakeId(hive, 64, "folder", name);
                    it.Name = name;
                    it.Cmd = f;
                    it.Scope = scope;
                    it.Kind = "folder";
                    it.Source = "启动文件夹";
                    it.Enabled = !IsDisabled(hive, 64, "folder", name);
                    it.Admin = hive == "HKLM";
                    list.Add(it);
                }
            }
            catch { }
        }

        /* ---------- 开关 ---------- */

        /// <summary>只写 StartupApproved 标记：禁用写 02 标记，启用直接删掉该标记。</summary>
        public static string ToggleJson(string id, bool on)
        {
            string hive, kind, name;
            int view;
            StringBuilder sb = new StringBuilder();
            sb.Append("{\"type\":\"startupResult\"");

            if (!ParseId(id, out hive, out view, out kind, out name))
            {
                sb.Append(",\"ok\":false,\"msg\":").Append(Json.Quote("这条启动项已失效，请刷新后重试"));
                sb.Append('}');
                return sb.ToString();
            }

            string path = kind == "folder" ? ApprFolder : (view == 32 ? ApprRun32 : ApprRun);
            string msg = "";
            bool ok = true;
            try
            {
                using (RegistryKey k = Base(hive, view).CreateSubKey(path))
                {
                    if (on) k.DeleteValue(name, false);
                    else k.SetValue(name, new byte[] { 2, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0 }, RegistryValueKind.Binary);
                    k.Flush();
                }
                msg = on ? ("已启用 " + name) : ("已禁用 " + name + "，下次开机不再自动运行");
            }
            catch (UnauthorizedAccessException)
            {
                ok = false;
                msg = "需要以管理员身份运行才能修改这台机器上所有用户的启动项";
            }
            catch (Exception ex)
            {
                ok = false;
                msg = "修改失败：" + ex.Message;
            }

            sb.Append(",\"ok\":").Append(ok ? "true" : "false");
            sb.Append(",\"msg\":").Append(Json.Quote(msg));
            sb.Append('}');
            return sb.ToString();
        }

        /* ---------- 开机耗时：诊断-性能日志里的 100 号事件 ---------- */

        private class BootRow
        {
            public string Time = "";
            public long BootMs = 0;
            public long MainMs = 0;
        }

        private static List<BootRow> BootRows(int max)
        {
            List<BootRow> rows = new List<BootRow>();
            try
            {
                EventLogQuery q = new EventLogQuery(
                    "Microsoft-Windows-Diagnostics-Performance/Operational",
                    PathType.LogName, "*[System[(EventID=100)]]");
                q.ReverseDirection = true;
                q.TolerateQueryErrors = true;
                using (EventLogReader r = new EventLogReader(q))
                {
                    for (int i = 0; i < max; i++)
                    {
                        EventRecord ev = r.ReadEvent();
                        if (ev == null) break;
                        using (ev)
                        {
                            string xml = ev.ToXml();
                            BootRow row = new BootRow();
                            try { row.Time = ev.TimeCreated.HasValue ? ev.TimeCreated.Value.ToString("MM-dd HH:mm") : ""; }
                            catch { }
                            row.BootMs = Pick(xml, "BootTime");
                            row.MainMs = Pick(xml, "MainPathBootTime");
                            rows.Add(row);
                        }
                    }
                }
            }
            catch { }
            return rows;
        }

        private static long Pick(string xml, string name)
        {
            try
            {
                /* 事件 XML 的属性用单引号（Name='BootTime'），别只按双引号写正则 */
                Match m = Regex.Match(xml, "Name=['\"]" + name + "['\"]>(\\d+)<");
                if (!m.Success) return 0;
                long v = 0;
                long.TryParse(m.Groups[1].Value, out v);
                return v;
            }
            catch { return 0; }
        }

        /* ---------- 自检：在 HKCU 真建一条临时启动项，跑一遍关闭/恢复/清理 ---------- */

        public static void SelfCheck(StringBuilder sb)
        {
            sb.AppendLine("[启动项]");
            try
            {
                List<Item> items = Collect();
                int off = 0, user = 0, machine = 0, folder = 0;
                foreach (Item it in items)
                {
                    if (!it.Enabled) off++;
                    if (it.Scope == "user") user++; else machine++;
                    if (it.Kind == "folder") folder++;
                }
                sb.AppendLine("  枚举 " + items.Count + " 项：当前用户 " + user + " / 所有用户 " + machine
                    + "，其中启动文件夹 " + folder + " 项，已禁用 " + off + " 项");
                List<BootRow> boot = BootRows(3);
                sb.AppendLine("  开机记录 " + boot.Count + " 条"
                    + (boot.Count > 0 ? "，最近一次 " + (boot[0].BootMs / 1000) + " 秒（核心 " + (boot[0].MainMs / 1000) + " 秒）" : ""));
            }
            catch (Exception ex)
            {
                sb.AppendLine("  !! 枚举失败：" + ex.Message);
            }

            string name = "WinTuneSelfTest";
            string id = MakeId("HKCU", 64, "run", name);
            try
            {
                using (RegistryKey k = Base("HKCU", 64).CreateSubKey(RunPath))
                    k.SetValue(name, "cmd.exe /c exit", RegistryValueKind.String);
                bool e1 = !IsDisabled("HKCU", 64, "run", name);
                ToggleJson(id, false);
                bool e2 = !IsDisabled("HKCU", 64, "run", name);
                ToggleJson(id, true);
                bool e3 = !IsDisabled("HKCU", 64, "run", name);
                sb.AppendLine("  开关往返：初始启用=" + e1 + " 关闭后=" + e2 + " 恢复后=" + e3
                    + (e1 && !e2 && e3 ? "  通过 ✔" : "  !! 缺陷"));
            }
            catch (Exception ex)
            {
                sb.AppendLine("  !! 开关测试失败：" + ex.Message);
            }
            finally
            {
                try
                {
                    using (RegistryKey k = Base("HKCU", 64).OpenSubKey(RunPath, true))
                        if (k != null) k.DeleteValue(name, false);
                    using (RegistryKey k = Base("HKCU", 64).OpenSubKey(ApprRun, true))
                        if (k != null) k.DeleteValue(name, false);
                    sb.AppendLine("  临时项已清理");
                }
                catch (Exception ex) { sb.AppendLine("  !! 清理失败：" + ex.Message); }
            }
            sb.AppendLine();
        }

        /* ---------- 给界面 ---------- */

        public static string ListJson()
        {
            StringBuilder sb = new StringBuilder(8192);
            List<Item> items = Collect();
            int off = 0;

            sb.Append("{\"type\":\"startupList\"");
            sb.Append(",\"items\":[");
            for (int i = 0; i < items.Count; i++)
            {
                Item it = items[i];
                if (!it.Enabled) off++;
                if (i > 0) sb.Append(',');
                sb.Append(new JB()
                    .Add("id", it.Id).Add("name", it.Name).Add("cmd", it.Cmd)
                    .Add("scope", it.Scope).Add("kind", it.Kind).Add("src", it.Source)
                    .Add("on", it.Enabled).Add("admin", it.Admin)
                    .End());
            }
            sb.Append(']');
            sb.Append(",\"total\":").Append(items.Count);
            sb.Append(",\"off\":").Append(off);
            sb.Append(",\"admin\":").Append(SysInfo.IsAdmin() ? "true" : "false");

            List<BootRow> boot = BootRows(5);
            sb.Append(",\"boot\":[");
            for (int i = 0; i < boot.Count; i++)
            {
                if (i > 0) sb.Append(',');
                sb.Append(new JB()
                    .Add("t", boot[i].Time)
                    .Add("sec", (int)(boot[i].BootMs / 1000))
                    .Add("core", (int)(boot[i].MainMs / 1000))
                    .End());
            }
            sb.Append(']');
            sb.Append(",\"bootNote\":").Append(Json.Quote(
                boot.Count > 0 ? "" : "系统诊断日志里还没有可读的开机记录"));
            sb.Append('}');
            return sb.ToString();
        }
    }
}