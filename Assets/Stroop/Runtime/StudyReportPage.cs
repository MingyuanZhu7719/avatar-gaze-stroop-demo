#if !UNITY_5_3_OR_NEWER
using System;
using System.Globalization;
using System.IO;
using System.Text;

namespace AvatarStroop.Runtime
{
    // Both protocols share the offline page, formatting and escaping.
    // Only static markup goes to Add. Escape recording text with H, Row, Note or Pill.
    internal abstract class StudyReportPage
    {
        readonly StringBuilder html = new StringBuilder(Header);
        protected static readonly CultureInfo Inv = CultureInfo.InvariantCulture;
        protected static string H(object value) => (Convert.ToString(value, Inv) ?? "").Replace("&", "&amp;").Replace("<", "&lt;")
            .Replace(">", "&gt;").Replace("\"", "&quot;").Replace("'", "&#39;");
        protected static string N(double? n, int places = 0) => !n.HasValue ? "—" : n.Value.ToString("N" + places, Inv);
        protected static string Ms(double? s, int places = 2) => !s.HasValue ? "—" : N(s * 1000, places);
        protected static string P(double? fraction) => fraction.HasValue ? N(100 * fraction, 2) + "%" : "—";
        protected static string Share(double count, double total) => P(total > 0 ? (double?) (count / total) : null);
        protected static string CountLabel(int n, string singular, string plural) => N(n) + " " + (n == 1 ? singular : plural);
        protected void Add(params object[] pieces)
        {
            foreach (var part in pieces)
                html.Append(Convert.ToString(part, Inv));
        }
        protected void Stat(string name, string value)
        {
            Add("<div class='stat'><span>", H(name), "</span><b>", H(value), "</b></div>");
        }
        protected void Pill(string text, string style = "")
        {
            Add("<span class='pill ", style, "'>", H(text), "</span>");
        }
        protected void Begin(params string[] columns)
        {
            Add("<div class='scroll' tabindex='0'><table><thead><tr>");
            foreach (var name in columns)
                Add("<th scope='col'>", H(name), "</th>");
            Add("</tr></thead><tbody>");
        }
        protected void Row(params object[] cells)
        {
            Add("<tr>");
            foreach (var cell in cells)
                Add("<td>", H(cell), "</td>");
            Add("</tr>");
        }
        protected void End()
        {
            Add("</tbody></table></div>");
        }
        protected void Note(string text, bool warn = false)
        {
            Add("<div class='note", warn ? " warn" : "", "'>", H(text), "</div>");
        }
        protected void Links(string heading, params string[] tables)
        {
            Add("<h4>", H(heading), "</h4><div class='links'>");
            foreach (string name in tables)
                Add("<a href='", name, ".csv'>", name, "</a>");
            Add("</div>");
        }

        protected void Save(string directory)
        {
            File.WriteAllText(StudyAnalysisFiles.FileSystemPath(Path.Combine(directory, "report.html")),
                html.ToString(), new UTF8Encoding(false));
        }

        // This document can be opened directly with file://. There is no
        // JavaScript, remote font, tracking pixel or external graph service.
        const string Header = @"<!doctype html>
<html lang='en'><head><meta charset='utf-8'>
<meta name='viewport' content='width=device-width,initial-scale=1'>
<meta http-equiv='Content-Security-Policy' content=""default-src 'none'; style-src 'unsafe-inline'; base-uri 'none'; form-action 'none'"">
<title>Vive-Study | Session report</title>
<style>
:root{--navy:#152c41;--ink:#1b344b;--slate:#50657a;--accent:#006c68;--sea:#057c76;--blue:#3756b1;--amber:#874208;--line:#d8e3e8;--light:#f1f6f7}
*{box-sizing:border-box}html{background:#edf3f5;color:var(--ink);scroll-padding:16px}
body{margin:0;font:15px/1.65 'Segoe UI',system-ui,sans-serif;font-variant-numeric:tabular-nums}
main,header{max-width:1192px;margin:auto;padding:0 34px}
header{padding-top:26px;padding-bottom:18px;display:flex;align-items:center;justify-content:space-between;gap:12px;flex-wrap:wrap}
a{color:var(--accent);text-underline-offset:4px;text-decoration-thickness:1px}a:hover{color:var(--blue)}
a:focus-visible,summary:focus-visible{outline:3px solid #278dba;outline-offset:4px}
nav,.links,.pills{display:flex;gap:8px 18px;flex-wrap:wrap;align-items:center}
nav{font-weight:600;font-size:14px}nav a{text-decoration:none}
.brand{font-weight:750;font-size:21px;letter-spacing:-.4px;display:flex;align-items:center;gap:10px}
.brand i{display:block;width:33px;height:33px;border-radius:11px;background:var(--navy);position:relative}
.brand i:after{content:'';position:absolute;width:12px;height:12px;border:4px solid #55d7c2;border-top:none;border-left:none;transform:rotate(45deg);top:6px;left:9px;border-radius:2px}
.brand small{font-size:13px;color:var(--slate);letter-spacing:0;font-weight:500}
.hero{background:var(--navy);color:white;border-radius:20px;padding:33px 36px 28px}
.hero p{color:#d4e6ef;max-width:79ch;margin:12px 0 21px}
.eyebrow{color:var(--accent);font-size:12px;letter-spacing:1.3px;text-transform:uppercase;font-weight:700}
.hero .eyebrow{color:#83e2d5}.hero .stat{padding:18px 0 0;border-top:1px solid #466174}
.hero .stat span{color:#d3e5eb;line-height:1.4;text-wrap:balance}.hero .stat b{color:white}
h1,h2,h3,h4,p{margin:0}h1{font-size:clamp(23px,3.3vw,36px);line-height:1.35;letter-spacing:-.6px;margin:8px 0;text-wrap:balance}
h2{font-size:23px;line-height:1.4}h3{font-size:19px;line-height:1.5}h4{font-size:16px;margin:16px 0 5px}
p{margin:10px 0}small,.sub{color:var(--slate);font-size:13px}.sub{margin:6px 0}
section,.panel,article{min-width:0}section{margin:22px 0}.panel{background:#fff;border:1px solid var(--line);border-radius:16px;padding:24px 26px;margin:14px 0}
.panel>:last-child{margin-bottom:0}.session{margin:35px 0 12px}.session h2{margin-top:3px}
.head{display:flex;justify-content:space-between;align-items:baseline;gap:10px;flex-wrap:wrap}
.pill{display:inline-block;border-radius:6px;font-size:13px;font-weight:650;padding:3px 9px;background:#def4ef;color:#00655f}
.warn{color:var(--amber);background:#fff0dc}.dim{color:var(--slate);background:var(--light)}
.note{border-radius:8px;background:#eaf6f2;padding:13px 16px;margin:14px 0;color:#164d49}
.note.warn{background:#fff4e4;color:#73410e}
.stats{display:grid;grid-template-columns:repeat(4,minmax(0,1fr));gap:14px;margin:14px 0}
.stat span{display:block;font-size:13px;color:var(--slate)}.stat b{display:block;font-size:clamp(21px,2.5vw,29px);line-height:1.3;letter-spacing:-.55px}
.split{display:grid;grid-template-columns:1fr 1fr;gap:25px;align-items:start;margin-top:15px}.split>*{min-width:0}
code,.hash{font:12px/1.65 Consolas,'Courier New',monospace;overflow-wrap:anywhere;color:var(--slate)}
div,p,span,td,th,h1,h2,h3,h4{overflow-wrap:anywhere}
.scroll{margin:14px 0;overflow:auto;max-width:100%;border-radius:9px;border:1px solid var(--line)}
table{width:100%;border-collapse:collapse;text-align:right;font-size:14px;white-space:nowrap}
td,th{padding:10px 11px;border-bottom:1px solid #e4ebed}th{background:#f2f7f8;color:#455b6f;font-weight:600;font-size:13px}
th:first-child,td:first-child{text-align:left}.scroll:focus-visible,.plot:focus-visible{outline:2px solid var(--accent);outline-offset:2px}tr:last-child td{border:none}tbody tr:hover{background:#f3faf9}
.key{font-size:13px;display:flex;gap:6px 17px;flex-wrap:wrap;color:#405870;margin-top:14px}
.dot{color:var(--sea)}.square{color:var(--blue)}.cross{color:#ac4924}
.plot{overflow-x:auto;margin-top:15px;max-width:100%}svg{width:100%;min-width:590px;display:block}
svg text{fill:#52677b;font:13px 'Segoe UI',system-ui,sans-serif}
.bar{margin:10px 0 15px}.bar div{display:flex;align-items:baseline;justify-content:space-between;gap:6px 10px;flex-wrap:wrap;font-size:14px}
.bar i{display:block;height:9px;background:#e6edef;border-radius:4px;overflow:hidden;margin-top:5px}.bar i span{display:block;height:100%;background:var(--sea);border-radius:4px}
.bar i.blue span{background:var(--blue)}.bar i.gold span{background:#ba6526}
details{margin:13px 0}summary{cursor:pointer;font-weight:600;color:var(--accent)}
.links a{font-size:13px;overflow-wrap:anywhere}.files{margin-top:30px}.files h4{margin-top:19px}.files a{text-decoration:none;padding:4px 9px;border:1px solid var(--line);border-radius:5px}
pre{white-space:pre-wrap;overflow-wrap:anywhere}footer{flex-wrap:wrap;color:var(--slate);font-size:13px;padding:8px 0 36px;display:flex;justify-content:space-between;gap:10px}
@media(max-width:780px){main,header{padding-left:16px;padding-right:16px}.hero,.panel{padding:19px}.stats{grid-template-columns:1fr 1fr}.split{grid-template-columns:1fr;gap:8px}.panel{border-radius:12px}.hero{border-radius:14px}h2{font-size:21px}nav{gap:8px 16px}.hero .stat b{font-size:clamp(18px,4.7vw,24px)}.hero .stat{padding-top:12px}}
@media(max-width:400px){main,header{padding-left:10px;padding-right:10px}.panel,.hero{padding:15px}.brand small{font-size:11px}.stat b{font-size:20px}.stat span{font-size:12px}}
@media(max-width:350px){.brand{flex-wrap:wrap}.stats{gap:12px 10px}.hero .stat b{font-size:17px}.stat b{font-size:18px}.links a{overflow-wrap:anywhere}}
@media print{html,.hero{background:white;color:#162f49}.hero .stat b,.hero .stat span,.hero p,.hero .eyebrow{color:#162f49}.panel,figure,table{break-inside:avoid}main,header,.panel,.hero{padding:8px}.scroll,.plot{overflow:visible}svg{min-width:0}table{font-size:10px;white-space:normal}td,th{padding:4px}nav,.files{display:none}body{font-size:12px}}
</style></head><body id='top'>";
    }
}
#endif
