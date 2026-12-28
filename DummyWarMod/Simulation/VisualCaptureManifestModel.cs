using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;

namespace DummyWarMod.Simulation
{
    // Pure per-run ledger, with no Unity/file/global dependencies. Technical capture
    // completeness and aesthetic acceptance are deliberately different results.
    public sealed class VisualCaptureManifestModel
    {
        public const string Scenario = "npc_visual_gallery";
        public const string ReviewStatus = "NOT_REVIEWED";
        private readonly List<string> order = new List<string>();
        private readonly HashSet<string> expected = new HashSet<string>(StringComparer.Ordinal);
        private readonly HashSet<string> attempted = new HashSet<string>(StringComparer.Ordinal);
        private readonly HashSet<string> written = new HashSet<string>(StringComparer.Ordinal);
        private readonly Dictionary<string, string> seenDigests = new Dictionary<string, string>(StringComparer.Ordinal);
        private readonly Dictionary<string, string> notes = new Dictionary<string, string>(StringComparer.Ordinal);
        public int ExpectedCount => order.Count;
        public int WrittenCount => written.Count;
        public int FlatCount { get; private set; }
        public int UnexpectedMatches { get; private set; }
        public int Errors { get; private set; }
        public string FirstError { get; private set; }
        public bool CaptureComplete => WrittenCount == ExpectedCount;
        public bool ChecksPass => CaptureComplete && Errors == 0 && FlatCount == 0;
        public IEnumerable<string> ExpectedFiles => order.AsReadOnly();

        public VisualCaptureManifestModel()
        {
            foreach (int variant in new[] { 0, 2, 4 })
            foreach (string kind in new[] { "man", "woman", "child", "elderly" })
            {
                string key = kind + "_v" + variant.ToString(CultureInfo.InvariantCulture);
                foreach (string suffix in new[] { "body_0", "body_45", "body_90", "head" })
                    Add(key + "_" + suffix + ".png");
                if (kind == "child")
                    foreach (string pose in new[] { "open", "minimum", "reopen" })
                        Add(key + "_blink_" + pose + ".png");
            }
        }
        private void Add(string name) { expected.Add(name); order.Add(name); }

        public void Fail(string detail)
        {
            if (Errors == 0) FirstError = detail;
            Errors++;
        }

        // Both genuine publication and synthetic failure fixtures use this boundary.
        public bool TryPublish(string label, Action write)
        {
            try { write(); return true; }
            catch (Exception ex) { Fail("Could not publish " + label + ": " + ex.GetType().Name); return false; }
        }

        public bool Begin(string file)
        {
            if (file == null || !expected.Contains(file)) { Fail("Unexpected frame key"); return false; }
            if (!attempted.Add(file)) { Fail("Repeated frame key: " + file); return false; }
            return true;
        }

        public void Finish(string file, bool success, bool uniform, string digest)
        {
            if (file == null || !attempted.Contains(file) || notes.ContainsKey(file))
            { Fail("Unstarted or repeated frame completion"); return; }
            if (!success || string.IsNullOrEmpty(digest))
            { notes[file] = "write_failed"; Fail("PNG not committed: " + file); return; }
            written.Add(file);
            string note = "captured";
            if (uniform) { FlatCount++; note = "uniform_rgb"; }
            if (seenDigests.TryGetValue(digest, out string previous))
            {
                string left = RestingChildHead(file);
                bool expectedMatch = left != null && left == RestingChildHead(previous);
                if (!expectedMatch) UnexpectedMatches++;
                note += (expectedMatch ? ";expected_rest_match=" : ";review_exact_match=") + previous;
            }
            else seenDigests.Add(digest, file);
            notes[file] = note;
        }

        private static string RestingChildHead(string name)
        {
            if (!name.StartsWith("child_v", StringComparison.Ordinal)) return null;
            foreach (string suffix in new[] { "_head.png", "_blink_open.png", "_blink_reopen.png" })
                if (name.EndsWith(suffix, StringComparison.Ordinal))
                    return name.Substring(0, name.Length - suffix.Length);
            return null;
        }
        public bool WasWritten(string file) => written.Contains(file);
        public string Note(string file) => notes.TryGetValue(file, out string note) ? note : "missing";
        public string Missing()
        {
            var absent = new List<string>();
            foreach (string file in order) if (!written.Contains(file)) absent.Add(file);
            return string.Join(", ", absent);
        }

        // Proven dedicated TestLab startup: Boot -> MainMenu, or already in MainMenu.
        public static bool IsNeutralStartup(string scene) => scene == "Boot" || scene == "MainMenu";
        public static string Gate(IList<string> queue, string[] args, bool interactive, bool auto, bool noGraphics, bool screenshots, bool actors)
        {
            if (interactive || !auto || noGraphics || !screenshots)
                return "Requires non-interactive visual autorun with screenshots.";
            if (actors) return "Existing gameplay actors present; no scene transition allowed.";
            if (queue == null || queue.Count != 1 || !string.Equals(queue[0], Scenario, StringComparison.OrdinalIgnoreCase))
                return "Requires a gallery-only scenario queue.";
            int count = 0;
            foreach (string arg in args ?? Array.Empty<string>())
            {
                if (arg == null || !arg.StartsWith("--scenario=", StringComparison.OrdinalIgnoreCase)) continue;
                count++;
                if (!string.Equals(arg.Substring(11).Trim(), Scenario, StringComparison.OrdinalIgnoreCase))
                    return "Requires exactly --scenario=npc_visual_gallery.";
            }
            return count == 1 ? null : "Requires a single explicit --scenario=npc_visual_gallery.";
        }

        private static string Caption(string pose)
        {
            switch (pose)
            {
                case "body_0": return "В полный рост · спереди";
                case "body_45": return "В полный рост · три четверти";
                case "body_90": return "В полный рост · профиль";
                case "head": return "Лицо · крупный план";
                case "blink_open": return "Моргание · открыто";
                case "blink_minimum": return "Моргание · минимум";
                case "blink_reopen": return "Моргание · повторное открытие";
                default: return pose;
            }
        }

        public string HtmlIndex(int seed, string build)
        {
            var s = new StringBuilder("<!doctype html><html lang='ru'><meta charset='utf-8'><meta name='viewport' content='width=device-width,initial-scale=1'><title>TestLab · NPC</title><style>body{font:16px/1.5 system-ui,sans-serif;color:#e6e8e9;background:#1b2024;margin:24px auto;max-width:1200px;padding:0 14px}a{color:#a7d9ee}section{display:flex;flex-wrap:wrap;gap:.7rem;margin:1rem 0 2rem}h2{flex-basis:100%;margin:0}figure{margin:0;width:min(100%,260px);background:#2c333a;padding:8px}img{width:100%;height:auto;aspect-ratio:16/9}small{display:block;overflow-wrap:anywhere}</style><h1>Галерея NPC</h1>");
            s.Append("<p>Постановочные модели, не игровые NPC. Живые актёры и анимация глаз взрослых не проверялись. Оценка внешнего вида: не проведена.</p><p>seed: ").Append(seed.ToString(CultureInfo.InvariantCulture)).Append(" · build: ").Append((build ?? "unknown").Replace("&", "&amp;").Replace("<", "&lt;").Replace(">", "&gt;")).Append(" · PNG: ").Append(WrittenCount).Append('/').Append(ExpectedCount).Append(" · одноцветные: ").Append(FlatCount).Append(" · совпадения на проверку: ").Append(UnexpectedMatches).Append("</p><p><a href='manifest.tsv'>Метаданные кадров (TSV)</a> · <a href='coverage.txt'>Результат и ограничения</a></p>");
            string last = null;
            foreach (string file in order)
            {
                int cut = file.IndexOf('_', file.IndexOf('_') + 1);
                string group = file.Substring(0, cut);
                if (group != last)
                {
                    if (last != null) s.Append("</section>");
                    s.Append("<section><h2>").Append(group).Append("</h2>"); last = group;
                }
                string pose = file.Substring(cut + 1, file.Length - cut - 5);
                s.Append("<figure>");
                if (WasWritten(file)) s.Append("<a href='").Append(file).Append("'><img loading='lazy' width='1280' height='720' alt='").Append(group).Append(' ').Append(pose).Append("' src='").Append(file).Append("'></a>");
                s.Append("<figcaption>").Append(Caption(pose)).Append("<small>").Append(Note(file)).Append("</small></figcaption></figure>");
            }
            return s.Append("</section></html>").ToString();
        }
    }
}
