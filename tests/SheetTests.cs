using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Reflection;
using System.Text;
using System.Threading.Tasks;

namespace Pouch;

/// <summary>What Pouch reads at the beginning of each kind of file, and the files made to trip it. All samples are made here.</summary>
static class SheetTests
{
    static readonly Encoding Latin = Encoding.GetEncoding(28591);
    static string Save(string name, byte[] what) { var f = Path.Combine(Tests.Dir("sheets"), name); File.WriteAllBytes(f, what); return f; }
    static string Save(string name, string what) => Save(name, Encoding.UTF8.GetBytes(what));

    /// <summary>"T Title | H Heading | - bullet", so that a whole sheet can be compared at a glance.</summary>
    static string Say(Sheet s) => s == null ? "nothing" : s.Rows != null ? string.Join(" / ", s.Rows.Select(r => string.Join(",", r))) : string.Join(" | ", s.Lines.Select(l => l.Set switch { Set.Title => "T ", Set.Head => "H ", Set.Bullet => "- ", Set.Code => "> ", Set.Folder => "D ", Set.File => "F ", _ => "" } + l.Text));
    static void Reads(string name, string what, string wanted) => Tests.Same(Say(Reader.Read(Save(name, what))), wanted, name);
    static void Reads(string name, byte[] what, string wanted) => Tests.Same(Say(Reader.Read(Save(name, what))), wanted, name);

    // ---- making samples

    /// <summary>A zip written by hand, so that it can also be written wrong.</summary>
    static byte[] Zip(IEnumerable<(string Name, byte[] What)> files, bool pack = true)
    {
        using var m = new MemoryStream(); using var w = new BinaryWriter(m); var list = new MemoryStream(); var l = new BinaryWriter(list); var n = 0;
        foreach (var (name, what) in files)
        {
            var body = pack ? Deflate(what) : what; var called = Encoding.UTF8.GetBytes(name); var at = (int)m.Position; n++;
            void Common(BinaryWriter x) { x.Write((short)20); x.Write((short)0x800); x.Write((short)(pack ? 8 : 0)); x.Write(0); x.Write(0); x.Write(body.Length); x.Write(what.Length); x.Write((short)called.Length); x.Write((short)0); }
            w.Write(0x04034B50); Common(w); w.Write(called); w.Write(body);
            l.Write(0x02014B50); l.Write((short)20); Common(l); l.Write((short)0); l.Write((short)0); l.Write((short)0); l.Write(0); l.Write(at); l.Write(called);
        }
        var start = (int)m.Position; w.Write(list.ToArray()); w.Write(0x06054B50); w.Write(0); w.Write((short)n); w.Write((short)n); w.Write((int)list.Length); w.Write(start); w.Write((short)0); return m.ToArray();
    }
    static byte[] Zip(params (string Name, string What)[] files) => Zip(files.Select(f => (f.Name, Encoding.UTF8.GetBytes(f.What))));
    static byte[] Deflate(byte[] b) { using var m = new MemoryStream(); using (var d = new DeflateStream(m, CompressionLevel.Optimal, true)) d.Write(b, 0, b.Length); return m.ToArray(); }

    /// <summary>A PDF from its objects, the first one being the root and the last one what is known about it.</summary>
    static byte[] Pdf(string trailer, params string[] objects)
    {
        var b = new StringBuilder("%PDF-1.4\n%âãÏÓ\n"); var at = new List<int>();
        for (var n = 0; n < objects.Length; n++) { at.Add(b.Length); b.Append(n + 1).Append(" 0 obj\n").Append(objects[n]).Append("\nendobj\n"); }
        var xref = b.Length; b.Append("xref\n0 " + (at.Count + 1) + "\n0000000000 65535 f \n"); foreach (var x in at) b.Append(x.ToString("0000000000") + " 00000 n \n");
        return Latin.GetBytes(b + "trailer\n<</Size " + (at.Count + 1) + "/Root 1 0 R/Info " + at.Count + " 0 R" + trailer + ">>\nstartxref\n" + xref + "\n%%EOF\n");
    }
    static string Packed(string s) { var z = "x\u009c" + Latin.GetString(Deflate(Latin.GetBytes(s))) + "\0\0\0\0"; return "<</Length " + z.Length + "/Filter/FlateDecode>>\nstream\n" + z + "\nendstream"; }
    static byte[] Pdf(string font, string page, string title, string trailer = "", string map = "") =>
        Pdf(trailer, "<</Type/Catalog/Pages 2 0 R>>", "<</Type/Pages/Kids[3 0 R]/Count 1/Resources<</Font<</F1 5 0 R>>>>>>", "<</Type/Page/Parent 2 0 R/Contents 4 0 R>>", Packed(page), font, Packed(map), "<</Title" + title + "/Producer(Test)>>");
    const string Plain = "<</Type/Font/Subtype/TrueType/BaseFont/Arial/Encoding/WinAnsiEncoding>>";

    static byte[] Noise(int n) { var b = new byte[n]; new Random(7).NextBytes(b); return b; }

    // ---- one of each

    static void TestSheetHtml()
    {
        Reads("page.html", "<!DOCTYPE html><html><head><title>Caf&eacute; &amp; co</title><style>p{}</style><script>if (a<b) document.write('<p>no</p>')</script></head><body><nav><a>Home</a></nav><!-- <p>no</p> --><h1>Café &amp; co</h1><h2>Our\n   <em>menu</em></h2><p>Fresh&nbsp;bread,<br>every <b>day</b>.</p><ul><li>Tea</li><li><p>Coffee</p></li></ul><p hidden>no</p><div style='display: none'><div>no</div>no</div><p title='a > b'>End</p></body></html>",
            "T Café & co | H Our menu | Fresh bread, | every day. | - Tea | - Coffee | End");
        Reads("no title.htm", "<p>Before<h1>The<br>name</h1>after", "T The name | Before | after"); Reads("code.html", "<pre><code>if (x) {\n    go();\n}</code></pre>", "> if (x) { | >   go(); | > }");
        Reads("empty.html", "<html><head><script>x</script></head><body><div id=root></div></body></html>", "nothing");
        Reads("rows.html", "<table><tr><td>One<td>Two</tr><tr><td>3</td><td>4</td></tr></table>", "One Two | 3 4");
        Reads("page.xhtml", "<?xml version='1.0'?><html xmlns='http://www.w3.org/1999/xhtml'><head><title>X</title><script src='a.js'/></head><body><p>Seen</p></body></html>", "T X | Seen");
    }

    static void TestSheetNotes()
    {
        Reads("note.md", "---\ntitle: x\n---\n<!-- hidden\nstill -->\n[![Build](b.svg)](http://b)\n# The **plan** #\n\nFirst line\nsame paragraph with a [link](http://x.y) and `a_b * c`.\n\n## Next\n- [ ] milk\n- [x] bread\n* plain _one_\n> said\n\n```js\nif (a) {\n\tb();\n}\n```\n| A | B |\n|---|---|\n| 1 | 2 |\n",
            "T The plan | First line same paragraph with a link and a_b * c. | H Next | - ☐ milk | - ☑ bread | - plain one | said | > if (a) { | >   b(); | > } | A B | 1 2");
        Reads("under.md", "Title\n=====\n\nPart\n----\ntext\n\n***\nsnake_case_name 2*3*4 *.txt <b>bold</b> <https://a.b/c>", "T Title | H Part | text | snake_case_name 2*3*4 *.txt bold https://a.b/c"); Reads("html.md", "<h1 align=\"center\">Name</h1>\n<p align=\"center\"><img src=x></p>\nWords", "T Name | Words");
        Reads("note.txt", "Shopping\n\n- eggs\n• flour\nC:\\_temp\\x [1] <b>\n--------\n**done**", "Shopping | - eggs | - flour | H C:\\_temp\\x [1] <b> | done"); Reads("app.log", "2026-12-23 10:00 \u001b[31mERROR\u001b[0m disk\r\n2026-12-23 10:01 ok", "2026-12-23 10:00 ERROR disk | 2026-12-23 10:01 ok");
        Reads("letter.rtf", @"{\rtf1\ansi\ansicpg1252\deff0{\fonttbl{\f0 Arial;}}{\*\generator Word;}{\info{\title no}}\pard\b Bonjour Zo\'e9\b0\par" + "\r\n" + @"Un \{mot\} \u8364?5\~ici\par{\listtext\'b7\tab}Item\par}", "Bonjour Zoé | Un {mot} €5 ici | - Item");
    }

    static void TestSheetTables()
    {
        Reads("a.csv", "Name,City,Note\r\n\"Doe, Jane\",Paris,\"said \"\"hi\"\"\r\nand left\"\r\n\r\nBob,Rome", "Name,City,Note / Doe, Jane,Paris,said \"hi\" and left / Bob,Rome,"); Reads("semi.csv", "Prix;Qté\n1,5;2\n3,25;4", "Prix,Qté / 1,5,2 / 3,25,4");
        Reads("sep.csv", "sep=;\na;b\n1;2", "a,b / 1,2"); Reads("tab.tsv", "a\tb, c\td\n1\t\t3", "a,b, c,d / 1,,3"); Reads("pipe.csv", "a|b\n1|2", "a,b / 1,2"); Reads("one.csv", "mail\na@b.c", "mail / a@b.c");
        var big = Reader.Read(Save("big.csv", string.Join("\n", Enumerable.Range(0, 50).Select(r => string.Join(",", Enumerable.Range(0, 40).Select(c => new string('x', 60))))))); Tests.Check(big.Rows.Count == 12 && big.Rows.All(r => r.Length == 6 && r.All(c => c.Length == 24)), "a wide table is cut");
        Reads("1252.csv", Encoding.GetEncoding(1252).GetBytes("Prénom;Ville;Prix €\r\nZoé;Orléans;1,5\r\n"), "Prénom,Ville,Prix € / Zoé,Orléans,1,5");
    }

    static void TestSheetCode()
    {
        Reads("min.json", "{\"name\":\"a, {b}\",\"n\":[1,2],\"e\":{},\"deep\":{\"x\":true}," + "\"long\":\"" + new string('y', 200) + "\"}", "> { | >   \"name\": \"a, {b}\", | >   \"n\": [ | >     1, | >     2 | >   ], | >   \"e\": {}, | >   \"deep\": { | >     \"x\": true | >   }, | >   \"long\": \"" + new string('y', 149) + " | > }");
        Reads("nice.json", "{\n\t\"a\": 1,\n\t\"b\": {\n\t\t\"c\": 2\n\t}\n}", "> { | >   \"a\": 1, | >   \"b\": { | >     \"c\": 2 | >   } | > }"); Reads("a.jsonl", "{\"a\":1}\n{\"a\":2}", "> {\"a\":1} | > {\"a\":2}");
        Reads("lib.js", "/*!\n * Copyright (c) Someone\n */\n\n// what it does\nconst a = 1;", "> // what it does | > const a = 1;"); Reads("tool.py", "#!/usr/bin/env python\n# SPDX-License-Identifier: MIT\nimport os\n\ndef f():\n    if x:\n        pass", "> import os | > def f(): | >   if x: | >     pass"); Reads("keep.cs", "// The door.\nclass Door { }", "> // The door. | > class Door { }");
        var js = Say(Reader.Read(Save("lib.min.js", "!function(e,t){for(var i=0;i<9;i++){e(\"a;b\")}return t};" + new string('z', 300)))); Tests.Check(js.StartsWith("> !function(e,t){ | >   for(var i=0;i<9;i++){ | >     e(\"a;b\") | >   } | >   return t"), "minified script: " + js);
        Reads("one.xml", "<?xml version=\"1.0\"?><r><a k=\"1\">x</a><b/><c><d>y</d></c>" + "<e>" + new string('z', 140) + "</e></r>", "> <r> | >   <a k=\"1\">x</a> | >   <b/> | >   <c> | >     <d>y</d> | >   </c> | >   <e>" + new string('z', 140) + "</e> | > </r>");
        Reads("a.yaml", "# Copyright me\na:\n  b: 1", "> a: | >   b: 1"); Reads("a.ini", "[x]\ny=1", "> [x] | > y=1");
    }

    static void TestSheetArchives()
    {
        Reads("two.zip", Zip(("read me.txt", "x"), ("src/a.cs", "x"), ("src/b.cs", "x"), ("docs/", ""), ("__MACOSX/._a", "x")), "D src | D docs | F read me.txt"); Reads("single.zip", Zip(("app/", ""), ("app/one/x", ""), ("app/two.txt", "")), "D one | F two.txt"); Reads("lib.jar", Zip(("META-INF/MANIFEST.MF", "x"), ("a.class", "x")), "D META-INF | F a.class");
        Reads("front.zip", Encoding.ASCII.GetBytes("MZ something before").Concat(Zip(("a.txt", "x"))).ToArray(), "F a.txt"); Reads("none.zip", Zip(), "nothing"); Tests.Same(Reader.Read(Save("many.zip", Zip(Enumerable.Range(0, 100).Select(i => ("f" + i, new byte[1]))))).Lines.Count, 24, "no more than fits");
    }

    static void TestSheetOffice()
    {
        Reads("a.docx", Zip(("word/document.xml", "<w:document xmlns:w='x'><w:body><w:p><w:pPr><w:pStyle w:val='Titre'/></w:pPr><w:r><w:t>Le </w:t></w:r><w:r><w:t xml:space='preserve'>plan &amp; co</w:t></w:r></w:p><w:p/><w:p><w:pPr><w:pStyle w:val='Heading1'/></w:pPr><w:r><w:t>One</w:t></w:r></w:p><w:p><w:r><w:t>Text</w:t><w:tab/><w:t>more</w:t><w:instrText>PAGE</w:instrText></w:r></w:p><w:p><w:pPr><w:numPr/></w:pPr><w:r><w:t>item</w:t></w:r></w:p><w:tbl><w:tr><w:tc><w:p><w:r><w:t>a</w:t></w:r></w:p></w:tc><w:tc><w:p><w:r><w:t>b</w:t></w:r></w:p></w:tc></w:tr></w:tbl></w:body></w:document>")), "T Le plan & co | H One | Text more | - item | a b");
        Reads("a.pptx", Zip(("ppt/slides/slide1.xml", "<p:sld><p:sp><p:nvPr><p:ph type='body'/></p:nvPr><a:p><a:pPr><a:buChar char='•'/></a:pPr><a:r><a:t>point</a:t></a:r></a:p></p:sp><p:sp><p:ph type='ctrTitle'/><a:p><a:r><a:t>Big</a:t></a:r><a:br/><a:r><a:t>idea</a:t></a:r></a:p></p:sp><p:sp><p:ph type='sldNum'/><a:p><a:t>1</a:t></a:p></p:sp></p:sld>")), "T Big idea | - point");
        Reads("styled.pptx", Zip(("ppt/slides/slide1.xml", "<p:sld><p:sp><p:nvPr><p:ph type='title'/></p:nvPr><p:style><a:lnRef idx='1'><a:schemeClr val='accent1'/></a:lnRef></p:style><a:p><a:r><a:t>Kept</a:t></a:r></a:p></p:sp></p:sld>")), "T Kept");
        var jpeg = new System.Windows.Media.Imaging.JpegBitmapEncoder(); jpeg.Frames.Add(System.Windows.Media.Imaging.BitmapFrame.Create(System.Windows.Media.Imaging.BitmapSource.Create(256, 144, 96, 96, System.Windows.Media.PixelFormats.Bgr32, null, new byte[256 * 144 * 4], 1024))); using (var m = new MemoryStream()) { jpeg.Save(m); var deck = Save("deck.pptx", Zip(new[] { ("docProps/thumbnail.jpeg", m.ToArray()) })); Tests.Check(Reader.Slide(deck)?.SequenceEqual(m.ToArray()) == true, "the first slide as PowerPoint saved it"); }
        Tests.Check(Reader.Slide(Save("no.pptx", Zip(("a", "b")))) == null && Reader.Slide(Save("bad.pptx", "nothing")) == null, "or none");
        Reads("a.odt", Zip(("content.xml", "<office:document-content><office:automatic-styles><style:style style:name='P1' style:parent-style-name='Title'><style:x/></style:style></office:automatic-styles><office:text><text:p text:style-name='P1'>The name</text:p><text:h>Part</text:h><text:p>Some <text:span>words</text:span><text:s/>here</text:p><text:list><text:list-item><text:p>one</text:p></text:list-item></text:list></office:text></office:document-content>")), "T The name | H Part | Some words here | - one");
        Reads("a.odp", Zip(("content.xml", "<x><draw:page><draw:frame presentation:class='title'><draw:text-box><text:p>Hello</text:p></draw:text-box></draw:frame><draw:frame><text:p>there</text:p></draw:frame><presentation:notes><text:p>no</text:p></presentation:notes></draw:page><draw:page><text:p>no</text:p></draw:page></x>")), "T Hello | there");
        Reads("a.ods", Zip(("content.xml", "<x><table:table><table:table-row><table:table-cell><text:p>A</text:p></table:table-cell><table:table-cell table:number-columns-repeated='2'/><table:table-cell><text:p>B &amp; C</text:p></table:table-cell></table:table-row><table:table-row table:number-rows-repeated='1000'><table:table-cell table:number-columns-repeated='16384'/></table:table-row><table:table-row><table:table-cell><text:p>1</text:p></table:table-cell><table:table-cell table:number-columns-repeated='9999'/></table:table-row></table:table><table:table><table:table-row><table:table-cell><text:p>no</text:p></table:table-cell></table:table-row></table:table></x>")), "A,B & C / 1,");
        var keep = Text.Region; try
        {
            Text.Region = System.Globalization.CultureInfo.GetCultureInfo("fr-FR");
            Reads("a.xlsx", Zip(("xl/workbook.xml", "<workbook><sheets><sheet name='Old' sheetId='1' state='hidden' r:id='rId1'/><sheet name='S' sheetId='2' state='visible' r:id='rId2'/></sheets></workbook>"), ("xl/_rels/workbook.xml.rels", "<Relationships><Relationship Id='rId1' Target='worksheets/sheet1.xml'/><Relationship Id='rId2' Target='/xl/worksheets/sheet2.xml'/></Relationships>"),
                ("xl/styles.xml", "<styleSheet><numFmts><numFmt numFmtId='164' formatCode='dd/mm/yyyy'/></numFmts><cellStyleXfs><xf numFmtId='14'/></cellStyleXfs><cellXfs><xf numFmtId='0'/><xf numFmtId='164'><alignment/></xf></cellXfs></styleSheet>"), ("xl/sharedStrings.xml", "<sst><si><t>Date</t></si><si><r><t>To</t></r><r><t>tal</t></r><rPh><t>no</t></rPh></si></sst>"),
                ("xl/worksheets/sheet2.xml", "<worksheet><sheetData><row r='1'><c r='B1' t='s'><v>0</v></c><c r='D1' t='s'><v>1</v></c></row><row r='2'><c r='B2' s='1'><v>46014</v></c><c r='D2' s='0'><f>1+1</f><v>0.30000000000000004</v></c></row><row r='3'><c r='B3' t='inlineStr'><is><t>x &lt; y</t></is></c><c r='D3' t='b'><v>1</v></c></row></sheetData></worksheet>")), "Date,Total / 23/12/2025,0,3 / x < y,TRUE");
        }
        finally { Text.Region = keep; }
    }

    static void TestSheetPdf()
    {
        Reads("plain.pdf", Pdf(Plain, "BT /F1 12 Tf 72 700 Td (Invoice for the month) Tj 0 -14 Td [(Tot)20(al am)-10(ount)-300(due: 20 \\200)]TJ T* (Caf\\351 \\(central\\)) Tj ET", "(Invoice 42)"), "T Invoice 42 | Invoice for the month | Total amount due: 20 € | Café (central)");
        const string map = "begincmap 1 begincodespacerange <0000><FFFF> endcodespacerange 2 beginbfrange <0001><001A><0061> <0030><0031>[<00660069> <0020>] endbfrange 1 beginbfchar <0040><00C9> endbfchar endcmap", type0 = "<</Type/Font/Subtype/Type0/Encoding/Identity-H/ToUnicode 6 0 R>>";
        Reads("map.pdf", Pdf(type0, "BT /F1 9 Tf 1 0 0 1 10 700 Tm <004000140005> Tj 1 0 0 1 60 700 Tm <0030000E0005> Tj 1 0 0 1 10 680 Tm <00170 00F001200040013 0031 0008000500120005> Tj ET", "<FEFF00C90074>", "", map), "Éte fine | words here");
        Reads("no map.pdf", Pdf(type0.Replace("/ToUnicode 6 0 R", ""), "BT /F1 9 Tf <00140005001300140005> Tj ET", "(untitled)"), "nothing"); Reads("locked.pdf", Pdf(Plain, "BT /F1 12 Tf (Some words to read here) Tj ET", "(A title)", "/Encrypt 5 0 R"), "nothing");
        Reads("pieces.pdf", Pdf(Plain, "BT /F1 12 Tf (H) Tj 5 0 Td (e) Tj 5 0 Td (l) Tj 5 0 Td (l) Tj 5 0 Td (o) Tj ET", "(Microsoft Word - report.docx)"), "nothing"); Reads("name.pdf", Pdf(Plain, "", "(Our plan for 2027)"), "T Our plan for 2027"); Reads("file name.pdf", Pdf(Plain, "", "(plan_v2.indd)"), "nothing");
        Reads("steps.pdf", Pdf(Plain, "BT /F1 12 Tf 1 0 0 1 9 700 Tm (Quar) Tj 20 0 Td (terly r) Tj 30 0 Td (eport of the year) Tj ET BT 1 0 0 1 90 700 Tm (Two) Tj ET", "()"), "Quarterly report of the year Two"); Reads("words.pdf", Pdf(Plain, "BT /F1 12 Tf (Words) Tj 20 0 Td (placed) Tj 30 0 Td (alone) Tj ET", "()"), "Words placed alone");
        Reads("wrong.pdf", "%PDF-1.4\nstartxref\n99999999\n%%EOF", "nothing"); Reads("not.pdf", Noise(5000), "nothing");
    }

    // ---- traps

    static void TestSheetTraps()
    {
        var line = Say(Reader.Read(Save("min.html", "<html><head><title>Mini</title><style>" + string.Concat(Enumerable.Repeat(".a{b:c}", 2000)) + "</style></head><body>" + string.Concat(Enumerable.Repeat("<div class=x><span>word</span> next</div>", 900)) + "</body></html>"))); Tests.Check(line.StartsWith("T Mini | word next | word next"), "a page on one line");
        using (var f = File.Create(Path.Combine(Tests.Dir("sheets"), "huge.txt"))) { var part = Encoding.UTF8.GetBytes(string.Concat(Enumerable.Repeat("a line of a very long journal é\r\n", 32768))); for (var n = 0; n < 20; n++) f.Write(part, 0, part.Length); }
        Tests.Same(Reader.Read(Path.Combine(Tests.Dir("sheets"), "huge.txt")).Lines.Count, 24, "20 MB of text");
        Reads("cut.txt", new string(' ', 65529) + "ok à é", "ok à"); Reads("cut in two.txt", new string(' ', 65532) + "abcé", "abc"); Reads("cut plain.txt", new string(' ', 65533) + "ab" + "é", "ab"); Reads("emoji.txt", new string('a', 159) + "😀", new string('a', 159));

        var bomb = Zip(new[] { ("word/document.xml", Encoding.UTF8.GetBytes("<w:p><w:t>start</w:t></w:p><w:p><w:t>" + new string('b', 60_000_000))) }); Tests.Check(bomb.Length < 100000, "a small file that holds a huge one"); Reads("bomb.docx", bomb, "start | " + new string('b', 160));
        var good = Zip(("a.txt", "hello"), ("b/c.txt", "hello")); var end = good.Length - 22; byte[] With(int at, int v) { var b = (byte[])good.Clone(); BitConverter.GetBytes(v).CopyTo(b, at); return b; }
        Reads("directory too far.zip", With(end + 16, 99999999), "nothing"); Reads("directory beside.zip", With(end + 12, 7), "nothing"); Reads("directory negative.zip", With(end + 12, -1), "nothing"); Reads("cut.zip", good.Take(good.Length / 2).ToArray(), "nothing"); var lost = Zip(("word/document.xml", "<w:p><w:t>x</w:t></w:p>")); BitConverter.GetBytes(12345).CopyTo(lost, lost.Length - 22 - "word/document.xml".Length - 4); Reads("place.docx", lost, "nothing"); var hurt = Zip(("word/document.xml", new string('q', 50) + "<w:p>")); for (var i = 47; i < 53; i++) hurt[i] = 0xFF; Reads("hurt.docx", hurt, "nothing");

        foreach (var e in new Encoding[] { Encoding.Unicode, Encoding.BigEndianUnicode, new UTF8Encoding(true) }) { Reads("bom.txt", e.GetPreamble().Concat(e.GetBytes("Été à la mer")).ToArray(), "Été à la mer"); Reads("no bom.txt", e.GetBytes("Summer été"), "Summer été"); }
        Reads("1252.txt", Encoding.GetEncoding(1252).GetBytes("Déjà vu – 5 €"), "Déjà vu – 5 €"); Reads("nearly.txt", Encoding.UTF8.GetBytes("Déjà vu été").Concat(new byte[] { 0xE9 }).ToArray(), "Déjà vu été");

        var secret = Save("secret.txt", "TOP SECRET"); var xml = "<!DOCTYPE r [<!ENTITY x SYSTEM \"" + new Uri(secret) + "\"><!ENTITY a \"aa\"><!ENTITY b \"&a;&a;\">]><r>&x;&b;</r>"; var said = Say(Reader.Read(Save("entity.xml", xml))); Tests.Check(said != "nothing" && !said.Contains("TOP"), "an entity is not followed: " + said);
        said = Say(Reader.Read(Save("entity.docx", Zip(("word/document.xml", xml.Replace("<r>", "<r><w:p><w:t>seen ").Replace("</r>", "</w:t></w:p></r>")))))); Tests.Check(!said.Contains("TOP") && said.StartsWith("seen"), "nor inside a document: " + said);

        var held = Save("held.txt", "words"); using (new FileStream(held, FileMode.Open, FileAccess.ReadWrite, FileShare.ReadWrite)) Tests.Same(Say(Reader.Read(held)), "words", "open in a program that shares"); using (new FileStream(held, FileMode.Open, FileAccess.ReadWrite, FileShare.None)) Tests.Same(Say(Reader.Read(held)), "nothing", "open in a program that does not");
        File.Delete(held); Tests.Check(!File.Exists(held), "never locked"); Tests.Check(Reader.Read(held) == null && Reader.Read(null) == null && Reader.Read(Tests.Dir("sheets")) == null && Reader.Read("a|b.txt") == null, "missing, no name, a folder, no file name");
        foreach (var kind in new[] { "txt", "html", "json", "csv", "rtf", "docx", "xlsx", "zip", "pdf", "exe", "png" }) { Reads("empty." + kind, new byte[0], "nothing"); Reads("noise." + kind, Noise(70000), "nothing"); Reads("short noise." + kind, new byte[] { 137, 80, 78, 71, 13, 10, 26, 10, 0, 0, 0, 13 }, "nothing"); }
        Reads("blank.txt", " \r\n\t\r\n", "nothing"); Reads("blank.csv", ",,,\n,,", "nothing"); Reads("signs.md", "---\n***\n", "nothing"); Reads("a.unknown", "words", "nothing");
    }

    static readonly Func<long> Used = (Func<long>)typeof(GC).GetMethod("GetAllocatedBytesForCurrentThread", BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic)?.CreateDelegate(typeof(Func<long>));

    /// <summary>All samples again, whole and cut anywhere, then text made to be slow. Nothing may take long, need much memory, or say more than fits.</summary>
    static void TestSheetWeight()
    {
        var d = Tests.Dir("sheets"); string R(string x, int n = 70000) => string.Concat(Enumerable.Repeat(x, n / x.Length)); Save("full.txt", R("Some words on a line of a note.\n")); Save("full.csv", R("one,two,three\n")); Save("full.md", R("# Part\nSome *words* here\n\n- one\n")); Save("full.html", R("<h2>Part</h2><p>Some <b>words</b> here</p>")); Save("full.cs", R("class A { }\n"));
        foreach (var kind in new[] { "html", "md", "txt", "rtf", "csv", "json", "xml", "js" }) { var n = 0; foreach (var x in new[] { "<", "<a ", "<p>", "<a b=\"", "<!--", "<p hidden>", "<title>", "&", "&#", "[", "![", "](", "*a ", "_", "**a", "`", "```\n", "{", "}", "\"", "(", "\\", "\\u", "{\\*", "/*", "#\n", "// licence\n", ",", ";", "\n", " ", "a:", "|", "'", "- ", "\u001b[" }) Save("slow " + n++ + "." + kind, (kind == "rtf" ? "{\\rtf1 " : "") + R(x)); }
        Save("slow many.zip", Zip(Enumerable.Range(0, 30000).Select(i => ("folder/file number " + i, new byte[0])), false)); Save("slow.pdf", Pdf("<</Subtype/Type0/ToUnicode 6 0 R>>", R("BT /F1 1 Tf <0001> Tj T* "), "(x)", "", "beginbfrange " + R("<0000><FFFF><0041>") + "endbfrange")); Save("slow cells.docx", Zip(("word/document.xml", R("<w:p>", 200000)))); Save("slow cells.ods", Zip(("content.xml", R("<table:table-cell table:number-columns-repeated='99999999'/>", 200000)))); Save("slow shared.xlsx", Zip(("xl/workbook.xml", "<sheet r:id='a'/>"), ("xl/_rels/workbook.xml.rels", "<Relationship Id='a' Target='s.xml'/>"), ("xl/s.xml", "<row><c t='s'><v>99999999</v></c></row>"), ("xl/sharedStrings.xml", R("<si/>", 200000))));

        var clock = new Stopwatch(); var worst = new Dictionary<string, (double Ms, long Kb, string File)>();
        void Weigh(string f)
        {
            var kind = (Path.GetFileName(f).StartsWith("slow") ? "made slow " : "") + Path.GetExtension(f); var before = Used?.Invoke() ?? 0; clock.Restart(); var s = Reader.Read(f); var ms = clock.Elapsed.TotalMilliseconds; var kb = ((Used?.Invoke() ?? 0) - before) / 1024;
            // Another program can take the processor for a moment: only what is slow every time counts.
            for (var n = 0; n < 3 && ms > 2; n++) { clock.Restart(); Reader.Read(f); ms = Math.Min(ms, clock.Elapsed.TotalMilliseconds); }
            Tests.Check(ms < 30, $"{Path.GetFileName(f)} takes {ms:0} ms"); Tests.Check(kb < (kind[0] == 'm' ? 4000 : 1000), $"{Path.GetFileName(f)} uses {kb} KB");
            var had = worst.TryGetValue(kind, out var w); worst[kind] = (Math.Max(w.Ms, ms), Math.Max(w.Kb, kb), !had || ms > w.Ms ? Path.GetFileName(f) : w.File); if (s == null) return;
            Tests.Check(s.Lines.Count <= 24 && s.Lines.All(l => l.Text.Length <= 160 && l.Text.Trim() != "" && !l.Text.Any(c => char.IsControl(c) || c == '\uFFFD')) && s.Lines.Skip(1).All(l => l.Set != Set.Title), "lines of " + f); Tests.Check(s.Rows == null || s.Lines.Count == 0 && s.Rows.Count is > 0 and <= 12 && s.Rows.All(r => r.Length == s.Rows[0].Length && r.Length <= 6 && r.All(c => c != null && c.Length <= 24 && !c.Any(char.IsControl))), "rows of " + f);
        }
        var all = Directory.GetFiles(d); foreach (var f in all) Weigh(f);
        foreach (var k in worst.OrderBy(x => x.Key)) Console.WriteLine($"  {k.Key,-16} {k.Value.Ms,6:0.0} ms {k.Value.Kb,6} KB   {k.Value.File}");
        // Cut anywhere, or with a few bytes changed, a file may say less. It may not do harm.
        var small = all.Where(f => new FileInfo(f).Length < 100000 && !Path.GetFileName(f).StartsWith("slow")).ToList(); var chance = new Random(5); foreach (var f in small) { var b = File.ReadAllBytes(f); for (var n = 0; n < 6 && b.Length > 0; n++) { var c = n < 3 ? b.Take(chance.Next(b.Length)).ToArray() : (byte[])b.Clone(); if (n >= 3) for (var k = 0; k < 4; k++) c[chance.Next(c.Length)] = (byte)chance.Next(256); Weigh(Save("broken" + Path.GetExtension(f), c)); } }
        var alone = small.ToDictionary(f => f, f => Say(Reader.Read(f))); Parallel.ForEach(small.Concat(small), f => { if (Say(Reader.Read(f)) != alone[f]) Tests.Check(false, "the same from several threads: " + f); });
    }

    // ---- all of it, to be copied

    static string All(string f, bool shorter = false) { var t = Reader.Whole(f, out var cut); Tests.Same(cut, shorter, "cut, " + Path.GetFileName(f)); return t; }
    static void Copies(string name, string what, string wanted) => Tests.Same(All(Save(name, what)) ?? "nothing", wanted, "all of " + name);
    static void Copies(string name, byte[] what, string wanted) => Tests.Same(All(Save(name, what)) ?? "nothing", wanted, "all of " + name);
    static byte[] Docx(string body, params (string Name, string What)[] more) => Zip(more.Concat(new[] { ("word/document.xml", "<w:document><w:body>" + body + "</w:body></w:document>") }).ToArray());
    static string P(string text, string style = null) => "<w:p>" + (style == null ? "" : "<w:pPr>" + style + "</w:pPr>") + "<w:r><w:t xml:space='preserve'>" + text + "</w:t></w:r></w:p>";
    static string Links(params (string Id, string Kind, string To)[] all) => "<Relationships>" + string.Concat(all.Select(x => $"<Relationship Id='{x.Id}' Type='http://schemas.openxmlformats.org/officeDocument/2006/relationships/{x.Kind}' Target='{x.To}'/>")) + "</Relationships>";
    /// <summary>A workbook of these sheets, whose files are numbered the wrong way round.</summary>
    static byte[] Xlsx(string shared, params (string Name, string State, string Rows)[] sheets) => Zip(new[] { ("xl/workbook.xml", "<workbook><sheets>" + string.Concat(sheets.Select((s, i) => $"<sheet name='{s.Name}' sheetId='{i + 1}'{(s.State == "" ? "" : " state='" + s.State + "'")} r:id='r{i}'/>")) + "</sheets></workbook>"), ("xl/_rels/workbook.xml.rels", Links(sheets.Select((s, i) => ("r" + i, "worksheet", "worksheets/sheet" + (sheets.Length - i) + ".xml")).ToArray())),
        ("xl/styles.xml", "<styleSheet><numFmts><numFmt numFmtId='164' formatCode='dd/mm/yyyy'/></numFmts><cellXfs><xf numFmtId='0'/><xf numFmtId='164'/></cellXfs></styleSheet>"), ("xl/sharedStrings.xml", "<sst>" + shared + "</sst>") }.Concat(sheets.Select((s, i) => ("xl/worksheets/sheet" + (sheets.Length - i) + ".xml", "<worksheet><sheetData>" + s.Rows + "</sheetData></worksheet>"))).ToArray());

    static void TestWholeKinds()
    {
        foreach (var x in "txt log md markdown csv tsv tab json jsonl xml yaml yml toml ini cfg conf sql css scss less js mjs ts tsx jsx vue svelte py cs java kt swift c cpp h hpp go rs php rb lua r sh ps1 bat cmd srt vtt html htm xhtml rtf docx docm odt odp ods pptx pptm xlsx xlsm DOCX reg csproj env gitignore".Split(' ')) Tests.Check(Reader.HasText(@"C:\a.b\file." + x), "has text: " + x);
        foreach (var x in "pdf png jpg jpeg gif webp svg zip jar epub 7z exe dll doc xls ppt mp3 mp4 unknown".Split(' ')) Tests.Check(!Reader.HasText(@"C:\a.b\file." + x), "has none: " + x);
        Tests.Check(Reader.HasText("Dockerfile") && Reader.HasText(@"C:\x\LICENSE") && !Reader.HasText("photo") && !Reader.HasText("") && !Reader.HasText(null) && !Reader.HasText("a|b") && !Reader.HasText("a.") && !Reader.HasText("a.txt log"), "names without a kind");
        Copies("Makefile", "all:\n\tgo\n", "all:\n\tgo\n"); Tests.Check(Reader.Whole(null, out var cut) == null && !cut && Reader.Whole(Tests.Dir("sheets"), out cut) == null && Reader.Whole("a|b.txt", out cut) == null && Reader.Whole(@"C:\nowhere\a.txt", out cut) == null, "no file");
        Copies("a.zip", Zip(("a.txt", "x")), "nothing"); Copies("plain.pdf", Pdf(Plain, "BT /F1 12 Tf (Invoice for the month) Tj ET", "(Invoice 42)"), "nothing"); foreach (var kind in new[] { "txt", "html", "json", "csv", "rtf", "docx", "pptx", "xlsx", "odt", "ods", "exe" }) { Copies("empty." + kind, new byte[0], "nothing"); Copies("noise." + kind, Noise(70000), "nothing"); }
        var held = Save("held.docx", Docx(P("words"))); using (new FileStream(held, FileMode.Open, FileAccess.ReadWrite, FileShare.ReadWrite)) Tests.Same(All(held), "words", "open in a program that shares"); using (new FileStream(held, FileMode.Open, FileAccess.ReadWrite, FileShare.None)) Tests.Same(All(held), null, "open in a program that does not"); File.Delete(held); Tests.Check(!File.Exists(held), "never locked");
    }

    static void TestWholeText()
    {
        Copies("a.md", "---\ntitle: x\n---\n# The **plan** #\r\n\r\n* one\n\n\n```js\n\tb();  \n```\n", "---\ntitle: x\n---\n# The **plan** #\n\n* one\n\n\n```js\n\tb();  \n```\n"); Copies("a.csv", "sep=;\r\na;\"b\nc\"\r\n1;2", "sep=;\na;\"b\nc\"\n1;2"); Copies("mac.txt", "a\rb", "a\nb"); Copies("one line.json", "{\"a\":[1,2]}", "{\"a\":[1,2]}"); Copies("lib.js", "/* Copyright me */\nx", "/* Copyright me */\nx"); Copies("long.txt", new string('x', 5000) + "\n" + string.Join("\n", Enumerable.Range(0, 5000)), new string('x', 5000) + "\n" + string.Join("\n", Enumerable.Range(0, 5000)));
        foreach (var e in new Encoding[] { Encoding.Unicode, Encoding.BigEndianUnicode, new UTF8Encoding(true) }) Copies("bom.txt", e.GetPreamble().Concat(e.GetBytes("Été à la mer\r\n😀")).ToArray(), "Été à la mer\n😀"); Copies("1252.srt", Encoding.GetEncoding(1252).GetBytes("1\r\n00:00:01,000 --> 00:00:02,000\r\nDéjà vu – 5 €\r\n"), "1\n00:00:01,000 --> 00:00:02,000\nDéjà vu – 5 €\n"); Copies("blank.txt", " \r\n\t\r\n", "nothing");
        Copies("a.rtf", @"{\rtf1\ansi\ansicpg1252{\fonttbl{\f0 Arial;}}{\*\generator Word;}{\info{\title no}}{\headerr no}\pard\b Bonjour Zo\'e9\b0\par" + "\r\n" + @"Un \{mot\} \u8364?5\~ici{\footnote no}\par{\listtext\'b7\tab}Item\par\trowd a\cell b\cell\row End\par}", "Bonjour Zoé\nUn {mot} €5 ici\n- Item\na\tb\nEnd");
        Copies("mac.rtf", "{\\rtf1\\ansi\\uc0 It\\u8217 s here\\\n\\\nco\\_op\\\n}", "It’s here\nco-op"); Copies("long.rtf", @"{\rtf1 " + string.Concat(Enumerable.Repeat(@"word\par ", 9000)) + "}", string.Join("\n", Enumerable.Repeat("word", 9000)));
    }

    static void TestWholeHtml()
    {
        Copies("page.html", "<!DOCTYPE html><html><head><title>Caf&eacute; &amp; co</title><style>p{}</style><script>if (a<b) document.write('<p>no</p>')</script></head><body><nav><a>Home</a></nav><!-- <p>no</p> --><h1>Our\n   <em>menu</em></h1><p>Fresh&nbsp;bread,<br>every <b>day</b>.</p><ul><li>Tea</li>\n<li>\n<p>Coffee</p></li></ul><p hidden>no</p><div style='display: none'><div>no</div>no</div><noscript>no</noscript><svg><title>no</title></svg><p title='a > b'>End</p></body></html>", "Café & co\nHome\nOur menu\nFresh bread,\nevery day.\n- Tea\n- Coffee\nEnd");
        Copies("twice.html", "<title>Name</title><h1> Name </h1><p>x</p><p>x</p>", "Name\nx\nx"); Copies("pre.html", "<p>See</p><pre><code>if (x) {\n    go();\n}</code></pre><p>Done</p>", "See\nif (x) {\n    go();\n}\nDone"); Copies("empty.html", "<html><head><script>x</script></head><body><div id=root></div></body></html>", "nothing");
        Copies("rows.html", "<table><tr><th>Name</th><th>Price</th><th></th></tr>\n<tr>\n <td><p>Big</p><p>tea</p></td>\n <td></td>\n <td>3 €<br>each</td></tr><tr><td></td><td>x</td></tr></table>after", "Name\tPrice\nBig tea\t\t3 € each\n\tx\nafter"); Copies("open rows.html", "<table><tr><td>One<td>Two<tr><td>3<td>4</table>", "One\tTwo\n3\t4");
        Copies("mail.html", "<table><tr><td><h1>Hello</h1><p>You</p><table><tr><td>a</td><td>b</td></tr></table><ul><li>c</li></ul></td></tr><tr><td><p>Bye</p><p>Me</p></td></tr></table>", "Hello\nYou\na\tb\n- c\nBye\nMe"); Copies("never closed.html", "<p>a</p><p hidden>b<p>c</p><li aria-hidden=true>d<li>e", "a\nb\nc\n- d\n- e"); Copies("never closed again.html", string.Concat(Enumerable.Repeat("<li hidden>x", 20)) + "<div hidden>no</div>end", string.Join("\n", Enumerable.Repeat("- x", 20)) + "end");
        var many = string.Join("\n", Enumerable.Range(0, 3000).Select(i => "Line " + i + " " + new string('y', 300))); Copies("many.html", "<p>" + many.Replace("\n", "</p><p>") + "</p>", many); Copies("long run.html", "<p>" + new string('z', 9000) + "&amp;" + new string('z', 9000) + "</p>", new string('z', 9000) + "&" + new string('z', 9000));
    }

    static void TestWholeWord()
    {
        string T(string x) => "<w:r><w:t>" + x + "</w:t></w:r>"; const string styles = "<w:styles><w:latentStyles><w:lsdException w:name='heading 1'/></w:latentStyles><w:style w:styleId='Nagwek1'><w:name w:val='heading 1'/></w:style><w:style w:styleId='Mine'><w:name w:val='Mine'/><w:basedOn w:val='Nagwek1'/></w:style><w:style w:styleId='Punkt'><w:name w:val='List Bullet'/><w:pPr><w:numPr/></w:pPr></w:style></w:styles>";
        Copies("a.docx", Docx(P("Le plan &amp; co", "<w:pStyle w:val='Titre'/>") + "<w:p/>" + P("Text") + P("One", "<w:pStyle w:val='Heading1'/>") + "<w:p><w:r><w:t>Text</w:t><w:tab/><w:t>more</w:t><w:instrText>PAGE</w:instrText><w:br/><w:t>co</w:t><w:noBreakHyphen/><w:t>op</w:t><w:footnoteReference w:id='1'/></w:r></w:p>" + P("item", "<w:numPr/>") + P("none", "<w:numPr><w:numId w:val='0'/></w:numPr>"), ("word/footnotes.xml", "<w:footnotes>" + P("no") + "</w:footnotes>")), "Le plan & co\nText\n\nOne\nText\tmore\nco-op\n- item\nnone");
        Copies("styles.docx", Docx(P("a") + P("b", "<w:pStyle w:val='Nagwek1'/>") + P("c", "<w:pStyle w:val='Mine'/>") + P("d", "<w:pStyle w:val='Punkt'/>") + P("e", "<w:pStyle w:val='Punkt'/><w:pPrChange><w:pPr><w:pStyle w:val='Nagwek1'/></w:pPr></w:pPrChange>"), ("word/styles.xml", styles)), "a\n\nb\n\nc\n- d\n- e"); Copies("moved.docx", Zip(("_rels/.rels", Links(("a", "officeDocument", "/word/document2.xml"))), ("word/document2.xml", P("here"))), "here");
        Copies("rows.docx", Docx("<w:tbl><w:tr><w:tc>" + P("a") + P("b") + "</w:tc><w:tc><w:tcPr/><w:p/></w:tc><w:tc><w:tbl><w:tr><w:tc>" + P("c") + "</w:tc><w:tc>" + P("d") + "</w:tc></w:tr></w:tbl></w:tc></w:tr><w:tr><w:tc><w:p/></w:tc><w:tc>" + P("e", "<w:pStyle w:val='Heading1'/>") + "</w:tc></w:tr></w:tbl>" + P("after")), "a b\t\tc d\n\te\nafter");
        Copies("tracked.docx", Docx("<w:p><w:pPr><w:rPr><w:del w:id='1'/></w:rPr></w:pPr>" + T("Kept ") + "<w:del w:id='2'><w:r><w:delText>no</w:delText><w:t>no</w:t></w:r></w:del><w:ins w:id='3'>" + T("added") + "</w:ins><w:moveFrom w:id='4'>" + T("no") + "</w:moveFrom>" + T(" end") + "</w:p><w:p><w:del>" + T("no") + "</w:del></w:p>"), "Kept added end");
        Copies("box.docx", Docx("<w:p>" + T("Before") + "<w:r><mc:AlternateContent><mc:Choice><wps:wsp><wps:style><a:lnRef/></wps:style><wps:txbx><w:txbxContent>" + P("boxed") + "</w:txbxContent></wps:txbx></wps:wsp></mc:Choice><mc:Fallback><w:pict><w:txbxContent>" + P("boxed") + "</w:txbxContent></w:pict></mc:Fallback></mc:AlternateContent></w:r>" + T("after") + "</w:p>" + P("last")), "Before\nboxed\nafter\nlast");
        var many = Enumerable.Range(0, 3000).Select(i => "Paragraph " + i + " " + new string('y', i % 7 == 0 ? 6000 : 30)).Take(500).ToList(); Copies("many.docx", Docx(string.Concat(many.Select(x => P(x)))), string.Join("\n", many));
        Copies("a.odt", Zip(("content.xml", "<office:document-content><office:automatic-styles><style:style style:name='P1' style:parent-style-name='Title'><style:x/></style:style><number:text>no</number:text></office:automatic-styles><office:text><text:tracked-changes><text:changed-region><text:deletion><text:p>no</text:p></text:deletion></text:changed-region></text:tracked-changes><text:p text:style-name='P1'>The name</text:p><text:p>Some <text:span>words</text:span><text:s/>here<text:note><text:note-citation>1</text:note-citation><text:note-body><text:p>no</text:p></text:note-body></text:note>, <draw:frame><draw:image/><svg:title>no</svg:title><svg:desc>no</svg:desc></draw:frame>then<draw:frame><draw:text-box><text:p>boxed</text:p></draw:text-box></draw:frame> more <text:title>My</text:title><text:line-break/>end</text:p><text:h>Part</text:h><text:list><text:list-item><text:p>one</text:p><text:list><text:list-item><text:p>two</text:p></text:list-item></text:list></text:list-item></text:list><table:table><table:table-row><table:table-cell><text:p>a</text:p><text:p>b</text:p></table:table-cell><table:covered-table-cell/><table:table-cell><text:p>c</text:p></table:table-cell></table:table-row></table:table></office:text></office:document-content>")), "The name\nSome words here, then\nboxed\nmore My\nend\n\nPart\n- one\n- two\na b\t\tc");
    }

    static void TestWholeSlides()
    {
        string Sp(string kind, string x) => "<p:sp><p:nvPr>" + (kind == "" ? "" : "<p:ph type='" + kind + "'/>") + "</p:nvPr><p:style><a:lnRef/></p:style><p:txBody>" + x + "</p:txBody></p:sp>"; string A(string x) => "<a:p><a:r><a:t>" + x + "</a:t></a:r></a:p>";
        byte[] Deck(string ids, string rels) => Zip(("ppt/presentation.xml", "<p:presentation><p:sldMasterIdLst><p:sldMasterId id='9' r:id='m'/></p:sldMasterIdLst><p:sldIdLst>" + ids + "</p:sldIdLst><p:extLst><p14:sldId id='256'/></p:extLst></p:presentation>"), ("ppt/_rels/presentation.xml.rels", rels), ("ppt/slides/slide1.xml", "<p:sld show='0'>" + Sp("", A("hidden slide")) + "</p:sld>"),
            ("ppt/slides/slide2.xml", "<p:sld>" + Sp("body", "<a:p><a:pPr><a:buChar char='•'/></a:pPr><a:r><a:t>point</a:t></a:r></a:p>" + A("text")) + Sp("ctrTitle", "<a:p><a:r><a:t>Big</a:t></a:r><a:br/><a:r><a:t>idea</a:t></a:r></a:p>" + A("again")) + Sp("sldNum", A("7")) + Sp("dt", A("2027")) + Sp("ftr", A("foot")) + Sp("", "<a:p><a:fld type='slidenum'><a:t>7</a:t></a:fld></a:p>") + "<p:graphicFrame><a:tbl><a:tr><a:tc>" + A("a") + A("b") + "</a:tc><a:tc>" + A("c") + "</a:tc></a:tr></a:tbl></p:graphicFrame></p:sld>"),
            ("ppt/slides/slide3.xml", "<p:sld>" + Sp("title", A("Last")) + Sp("", A("words")) + "</p:sld>"), ("ppt/slides/slide4.xml", "<p:sld/>"), ("ppt/slides/slide5.xml", "<p:sld>" + A("not in the list") + "</p:sld>"), ("ppt/notesSlides/notesSlide1.xml", A("note")));
        const string ids = "<p:sldId id='256' r:id='c'/><p:sldId id='257' r:id='e'/><p:sldId id='258' r:id='a'/><p:sldId id='259' r:id='b'/>"; const string said = "Big idea\nagain\n- point\ntext\na b\tc\n\nhidden slide\n\nLast\nwords";
        Copies("a.pptx", Deck(ids, Links(("a", "slide", "slides/slide1.xml"), ("b", "slide", "/ppt/slides/slide3.xml"), ("c", "slide", "../ppt/slides/slide2.xml"), ("e", "slide", "slides/slide4.xml"), ("m", "slideMaster", "x.xml"))), said);
        Copies("loop.pptm", Deck("<p:sldId r:id='a'/><p:sldId r:id='a'/><p:sldId r:id='p'/><p:sldId r:id='none'/><p:sldId r:id='gone'/>", Links(("a", "slide", "slides/slide1.xml"), ("p", "slide", "presentation.xml"), ("gone", "slide", "slides/slide99.xml"))), "hidden slide");
        Copies("a.odp", Zip(("content.xml", "<x><presentation:footer-decl>no</presentation:footer-decl><draw:page draw:name='p1'><draw:frame presentation:class='title'><svg:title>no</svg:title><draw:text-box><text:p>Hello</text:p></draw:text-box></draw:frame><draw:custom-shape><text:p>there</text:p></draw:custom-shape><draw:frame presentation:class='page-number'><text:p>1</text:p></draw:frame><presentation:notes><text:p>no</text:p></presentation:notes></draw:page><draw:page/><draw:page><text:p>two<text:page-number>2</text:page-number></text:p></draw:page></x>")), "Hello\nthere\n\ntwo");
    }

    static void TestWholeSheets()
    {
        var keep = Text.Region; try
        {
            Text.Region = System.Globalization.CultureInfo.GetCultureInfo("fr-FR"); const string shared = "<si><t>Date</t></si><si><r><t>To</t></r><r><t>tal</t></r><rPh><t>no</t></rPh></si><si><t>one_x000D_\ntwo  &amp; three</t></si>";
            var rows = "<row r='2'><c r='B2' t='s'><v>0</v></c><c r='D2' t='s'><v>1</v></c></row><row r='3'><c r='B3' s='1'><v>46014</v></c><c r='D3' s='0'><f>1+1</f><v>0.30000000000000004</v></c></row><row r='5'><c r='C5' t='inlineStr'><is><r><t>x &lt; </t></r><r><t>y</t></r></is></c><c r='AD5' t='b'><v>1</v></c><c r='AE5' t='e'><v>#N/A</v></c></row><row r='6'><c r='B6' t='s'><v>2</v></c><c r='C6' t='s'><v>99</v></c></row><row r='900'><c r='B900' s='1'/></row>"; var said = "Date\t\tTotal\n23/12/2025\t\t0,3\n\n\tx < y" + new string('\t', 27) + "TRUE\t#N/A\none two  & three";
            Copies("one.xlsx", Xlsx(shared, ("Alone", "", rows), ("Old", "hidden", "<row><c><v>1</v></c></row>"), ("Older", "veryHidden", "<row><c><v>1</v></c></row>"), ("Empty", "", "")), said); Copies("three.xlsm", Xlsx(shared, ("A &amp; B", "visible", rows), ("Empty", "", ""), ("C", "", "<row><c><v>1</v></c><c><v>2.5</v></c></row><row><c><v>3</v></c></row>")), "A & B\n" + said + "\n\nC\n1\t2,5\n3");
            Copies("far.xlsx", Xlsx("", ("A", "", "<row r='1'><c r='A1'><v>1</v></c></row><row r='1048576'><c r='A1048576'><v>2</v></c></row>")), "1" + new string('\n', 99) + "2");
        }
        finally { Text.Region = keep; }
        const string cell = "<table:table-cell><text:p>"; Copies("a.ods", Zip(("content.xml", "<x><style:style style:name='ta2'><style:table-properties table:display='false'/></style:style><style:style style:name='ta1'><style:table-properties table:display='true'/></style:style><table:tracked-changes><table:table-cell><text:p>no</text:p></table:table-cell></table:tracked-changes><table:table table:name='First' table:style-name='ta1'><table:table-row><table:table-cell table:number-columns-repeated='2'/>" + cell + "A</text:p><text:p>and<text:line-break/>B</text:p><office:annotation><text:p>no</text:p></office:annotation></table:table-cell><table:table-cell table:number-columns-repeated='2'/>" + cell + "C &amp; D</text:p></table:table-cell></table:table-row><table:table-row table:number-rows-repeated='2'><table:table-cell table:number-columns-repeated='16384'/></table:table-row><table:table-row table:number-rows-repeated='2'><table:table-cell/><table:table-cell/><table:table-cell table:number-columns-repeated='3'><text:p>1</text:p></table:table-cell></table:table-row><table:table-row table:number-rows-repeated='1048000'><table:table-cell table:number-columns-repeated='16384'/></table:table-row></table:table><table:table table:name='No' table:style-name='ta2'><table:table-row>" + cell + "no</text:p></table:table-cell></table:table-row></table:table><table:table table:name='Last'><table:table-row>" + cell + "z</text:p></table:table-cell></table:table-row></table:table></x>")), "First\nA and B\t\t\tC & D\n\n\n1\t1\t1\n1\t1\t1\n\nLast\nz");
    }

    static void TestWholeNumbers()
    {
        var keep = Text.Region; try
        {
            Text.Region = System.Globalization.CultureInfo.GetCultureInfo("fr-FR"); string C(string v, int style = 0) => $"<c s='{style}'><v>{v}</v></c>";
            byte[] Book(string rows, string first = "") => Zip(("xl/workbook.xml", first + "<sheets><sheet name='A' r:id='a'/></sheets>"), ("xl/_rels/workbook.xml.rels", Links(("a", "worksheet", "s.xml"))), ("xl/s.xml", rows), ("xl/styles.xml", "<numFmts>" + string.Concat(new[] { "[hh]:mm:ss", "yyyy-mm-dd h:mm:ss", "dd/mm", "YYYY-MM-DD", "[$-409]h:mm\\ AM/PM;@", "#,##0 &quot;days&quot;", "[Red]0.0_d*s\\h", "[h]:mm", "General", "0.0%;[Red]-0.0%", "[$-40C]d\\ mmmm\\ yyyy" }.Select((x, i) => $"<numFmt numFmtId='{164 + i}' formatCode='{x}'/>")) + "</numFmts><cellXfs>" + string.Concat(new[] { 0, 21, 22, 20, 14 }.Concat(Enumerable.Range(164, 11)).Select(x => $"<xf numFmtId='{x}'/>")) + "</cellXfs>"));
            var f = Save("numbers.xlsx", Book("<row>" + C("1.0845") + C("48.856614") + C("0.00002") + C("0.30000000000000004") + C("-1234567.891") + "</row>")); Tests.Same(All(f), "1,0845\t48,856614\t0,00002\t0,3\t-1234567,891", "every decimal"); Tests.Same(Say(Reader.Read(f)), "1,08,48,86,0,0,3,-1234567,89", "but few in a preview");
            f = Save("times.xlsx", Book("<row>" + C("0.375", 1) + C("46014.5", 2) + C("0", 3) + C("1.25", 5) + C("46014.4375", 6) + C("46014", 7) + "</row><row>" + C("0.41666666", 1) + C("46014", 8) + C("0.75", 9) + C("3", 10) + C("2.5", 11) + C("1.5", 12) + "</row><row>" + C("46014", 4) + C("-1", 1) + C("0", 4) + C("2.5", 13) + "</row>"));
            Tests.Same(All(f), "09:00:00\t23/12/2025 12:00\t00:00\t30:00:00\t23/12/2025 10:30:00\t23/12/2025\n10:00:00\t23/12/2025\t18:00\t3\t2,5\t36:00\n23/12/2025\t-1\t0\t2,5", "times and dates"); Tests.Same(Say(Reader.Read(f)), "09:00:00,23/12/2025 12:00,00:00,30:00:00,23/12/2025 10:30:00,23/12/2025 / 10:00:00,23/12/2025,18:00,3,2,5,36:00 / 23/12/2025,-1,0,2,5,,", "in a preview too");
            f = Save("percent.xlsx", Book("<row>" + C("0.0725", 14) + C("-0.285", 14) + C("46014", 15) + C("15", 4) + C("60.5", 2) + "</row>")); Tests.Same(All(f), "7,25%\t-28,5%\t23/12/2025\t15/01/1900\t28/02/1900 12:00", "percentages, and the first days of 1900"); Tests.Same(Say(Reader.Read(f)), "7,25%,-28,5%,23/12/2025,15/01/1900,28/02/1900 12:00", "in a preview too");
            f = Save("1904.xlsx", Book("<row>" + C("44552", 4) + C("44552.5", 2) + C("0.5", 3) + C("7") + "</row>", "<workbookPr date1904='1'/>")); Tests.Same(All(f), "23/12/2025\t23/12/2025 12:00\t12:00\t7", "days counted from 1904"); Tests.Same(Say(Reader.Read(f)), "23/12/2025,23/12/2025 12:00,12:00,7", "in a preview too");
            f = Save("far.xlsx", Book("<row>" + C("1.2E-50") + C("1.23456789012345E-20") + C("1E+300") + C("1E+20") + C("1E-7") + "</row>")); Tests.Same(All(f), "1,2E-50\t1,23456789012345E-20\t1E+300\t100000000000000000000\t0,0000001", "very small and very large");
        }
        finally { Text.Region = keep; }
    }

    /// <summary>The record for archives over 4 GB, which some programs always write, with the numbers in it or in both places.</summary>
    static void TestWholeZip64()
    {
        foreach (var moved in new[] { false, true })
        {
            const string name = "word/document.xml"; var z = Docx(P("far")); int end = z.Length - 22, at = BitConverter.ToInt32(z, end + 16); var head = z.Skip(at).Take(end - at).ToArray(); var tail = z.Skip(end).ToArray(); using var m = new MemoryStream(); using var w = new BinaryWriter(m); w.Write(z, 0, at);
            if (moved)
            {
                using var x = new MemoryStream(); using var e = new BinaryWriter(x); e.Write((short)0x5455); e.Write((short)1); e.Write((byte)0); e.Write((short)1); e.Write((short)24); e.Write((long)BitConverter.ToInt32(head, 24)); e.Write((long)BitConverter.ToInt32(head, 20)); e.Write((long)BitConverter.ToInt32(head, 42));
                foreach (var p in new[] { 20, 24, 42 }) BitConverter.GetBytes(-1).CopyTo(head, p); BitConverter.GetBytes((short)x.Length).CopyTo(head, 30); head = head.Take(46 + name.Length).Concat(x.ToArray()).ToArray(); foreach (var p in new[] { 12, 16 }) BitConverter.GetBytes(-1).CopyTo(tail, p);
            }
            w.Write(head); w.Write(0x06064B50); w.Write(44L); w.Write((short)45); w.Write((short)45); w.Write(0L); w.Write(1L); w.Write(1L); w.Write((long)head.Length); w.Write((long)at); w.Write(0x07064B50); w.Write(0); w.Write((long)(at + head.Length)); w.Write(1); w.Write(tail);
            Copies("zip64.docx", m.ToArray(), "far"); Reads("zip64.docx", m.ToArray(), "far");
        }
    }

    static void TestWholePages()
    {
        Copies("margins.html", "<table><tr><td>&nbsp;</td><td><p>One</p><p>Two</p><ul><li>item</li></ul></td><td><p>&nbsp;</p></td></tr><tr><td></td><td><p>x</p></td></tr></table>", "One\nTwo\n- item\n\tx");
        Copies("no name.xhtml", "<html><head><title/></head><body><p>Seen</p></body></html>", "Seen"); Reads("no name.xhtml", "<html><head><title/></head><body><p>Seen</p></body></html>", "Seen");
        const string drawn = "<mrow><msup><mi>x</mi><mn>2</mn></msup></mrow>"; string Formula(string note) => "<math xmlns='m'><semantics>" + drawn + note + "</semantics></math>";
        Copies("formula.html", "<p>So " + Formula("<annotation encoding='application/x-tex'>x^2 &lt; y</annotation><annotation encoding='StarMath 5.0'>no</annotation>") + ", in <st1:City>Paris</st1:City> a <strike>b</strike> <my-word>c</my-word>.</p><table><tr><td>" + Formula("<annotation-xml><ci>no</ci></annotation-xml><annotation encoding='MathType-MTEF'>no</annotation>") + "</td><td><u-x>d</u-x> e</td></tr></table>", "So x^2 < y, in Paris a b c.\nx 2\td e");
        Copies("wikipedia.html", "<p>The <span class='mwe-math-element'><span class='mwe-math-mathml-inline mwe-math-mathml-a11y' style='display: none;'>" + Formula("<annotation encoding='application/x-tex'>{\\displaystyle x^{2}}</annotation>") + "</span><img src='x.svg' aria-hidden='true' alt='no'></span> of it.</p>", "The {\\displaystyle x^{2}} of it.");
        const string shut = "<p>a</p><dialog><p>no</p></dialog><dialog open><p>b</p></dialog><datalist><option>no</option></datalist><p>c</p>"; Copies("shut.html", shut, "a\nb\nc"); Reads("shut.html", shut, "a | b | c");
        var photo = new string('A', 5 << 20); Copies("photo.html", "<p>Before</p><p><img src='data:image/png;base64," + photo + "'>With</p><p>After</p>", "Before\nWith\nAfter"); Copies("photo.rtf", @"{\rtf1 {\pict\pngblip " + photo + @"}After\par}", "After");
    }

    /// <summary>What is large, and what is made to be: the beginning comes back, soon, and it is said that the rest is missing.</summary>
    static void TestWholeLimits()
    {
        const int most = Copy.Letters; string R(string x, int n) => new StringBuilder(n + x.Length).Insert(0, x, n / x.Length).ToString(); var clock = new Stopwatch();
        string Large(string name, byte[] what, bool cut, double seconds = 8, bool nothing = false)
        {
            var f = Save("large " + name, what); GC.Collect(); var before = Used?.Invoke() ?? 0; clock.Restart(); var t = Reader.Whole(f, out var shorter); var s = clock.Elapsed.TotalSeconds; var mb = ((Used?.Invoke() ?? 0) - before) >> 20; File.Delete(f);
            Console.WriteLine($"  {name,-22} {s * 1000,6:0} ms {mb,6} MB asked for in all, {Process.GetCurrentProcess().PeakWorkingSet64 >> 20,5} MB at most until now, {t?.Length ?? 0,8} letters"); Tests.Check(s < seconds, $"{name} takes {s:0.0} s"); Tests.Same(shorter, cut, "cut, " + name); Tests.Check((t == null) == nothing && (t?.Length ?? 0) <= most, "letters of " + name); return t ?? "";
        }
        byte[] B(string x) => Encoding.UTF8.GetBytes(x);
        Tests.Same(Large("exact.txt", B(new string('a', most)), false, 1).Length, most, "all that fits"); Tests.Same(Large("over.txt", B(new string('a', most + 1)), true, 1).Length, most, "and no more"); Tests.Same(Large("pair.txt", B(new string('a', most - 1) + "😀"), true, 1).Length, most - 1, "no half of a character"); Large("8 MB.log", B(R("a line of a journal é\r\n", 8 << 20)), true, 1); Large("4 MB.html", B(R("<div class=x><span>word</span> next</div>", 4 << 20)), false, 2); Large("4 MB.rtf", B(@"{\rtf1 " + R(@"\b word\b0 \par ", 4 << 20)), false, 2);

        // 10 MB of a real document, and 200,000 cells.
        var par = "<w:p w:rsidR='00A77B3E' w:rsidRDefault='00A77B3E'><w:pPr><w:spacing w:after='120'/><w:jc w:val='both'/></w:pPr><w:r w:rsidRPr='00C12345'><w:rPr><w:rFonts w:ascii='Arial' w:hAnsi='Arial'/><w:sz w:val='22'/></w:rPr><w:t xml:space='preserve'>Some words of a paragraph, written to be read. </w:t></w:r><w:r><w:rPr><w:b/></w:rPr><w:t>And more.</w:t></w:r></w:p>";
        var t = Large("10 MB.docx", Docx(R(par, 10 << 20)), false, 3); Tests.Check(t.EndsWith("read. And more.") && t.Split('\n').Length == (10 << 20) / par.Length, "every paragraph");
        var sheet = new StringBuilder(); for (var r = 1; r <= 10000; r++) { sheet.Append("<row r='" + r + "' spans='1:20'>"); for (var c = 0; c < 20; c++) sheet.Append("<c r='" + (char)('A' + c) + r + "' s='" + c % 2 + "'" + (c < 5 ? " t='s'><v>" + (r * 7 + c) % 5000 : "><v>" + (r + c * 1.5).ToString(System.Globalization.CultureInfo.InvariantCulture)) + "</v></c>"); sheet.Append("</row>"); }
        t = Large("200,000 cells.xlsx", Xlsx(string.Concat(Enumerable.Range(0, 5000).Select(i => "<si><t>w" + i + "</t></si>")), ("A", "", sheet.ToString())), false, 4); Tests.Check(t.Split('\n').Length == 10000 && t.Split('\n').All(l => l.Count(c => c == '\t') == 19) && t.StartsWith("w7\tw8\t"), "every cell");

        // Bombs: more than 40 MB in a part, 4 of them, and what makes a walker slow.
        const int part = 42_500_000; t = Large("bomb.docx", Docx(P("start") + "<w:p><w:r><w:t>" + new string('b', part)), true); Tests.Check(t.StartsWith("start\nbbb") && t.Length == most, "the beginning of a bomb"); foreach (var x in new[] { "<w:p>", "<w:del>", "<w:p hidden='", "<w:t>&", "<w:tr><w:tc><w:p><w:t>" }) Large("deep " + new string(x.Where(char.IsLetter).ToArray()) + ".docx", Docx(P("start") + R(x, x == "<w:p>" ? part : part / 4)), x == "<w:p>", 5);
        var slide = B("<p:sld><a:p><a:t>x</a:t></a:p>" + R("<a:r>", part)); Large("4 bombs.pptx", Zip(new[] { ("ppt/presentation.xml", B(string.Concat(Enumerable.Range(0, 4).Select(i => $"<p:sldId r:id='s{i}'/>")))), ("ppt/_rels/presentation.xml.rels", B(Links(Enumerable.Range(0, 4).Select(i => ("s" + i, "slide", i + ".xml")).ToArray()))) }.Concat(Enumerable.Range(0, 4).Select(i => ("ppt/" + i + ".xml", slide)))), true, 15);
        t = Large("titles.pptx", Zip(("ppt/presentation.xml", "<p:sldId r:id='s'/>"), ("ppt/_rels/presentation.xml.rels", Links(("s", "slide", "s.xml"))), ("ppt/s.xml", "<p:sp><a:p><a:t>" + new string('x', 900000) + "</a:t></a:p></p:sp><p:sp><p:ph type='title'/>" + R("<a:p><a:t>t</a:t></a:p>", 6_000_000))), false); Large("many slides.pptx", Zip(new[] { ("ppt/presentation.xml", B(string.Concat(Enumerable.Range(0, 20000).Select(i => $"<p:sldId r:id='s{i}'/>")))), ("ppt/_rels/presentation.xml.rels", B(Links(Enumerable.Range(0, 20000).Select(i => ("s" + i, "slide", i + ".xml")).ToArray()))) }.Concat(Enumerable.Range(0, 20000).Select(i => ("ppt/" + i + ".xml", B("<a:p><a:t>x</a:t></a:p>"))))), false);
        Large("many shared.xlsx", Xlsx(R("<si/>", part), ("A", "", "<row><c><v>1</v></c></row>")), true); Large("big shared.xlsx", Xlsx("<si><t>" + new string('s', 1000) + "</t></si>", ("A", "", R("<row><c t='s'><v>0</v></c></row>", part))), true); Large("many cells.xlsx", Xlsx("", ("A", "", "<row>" + R("<c><v>1</v></c>", part))), true); Large("wide.xlsx", Xlsx("", ("A", "", R("<row><c r='A1'><v>1</v></c><c r='ZZZZZZ1'><v>1</v></c></row>", 2_000_000))), true); Large("runs.xlsx", Xlsx("", ("A", "", "<row><c t='inlineStr'><is>" + R("<t>a</t>", part))), false, 8, true); Large("no value.xlsx", Xlsx("", ("A", "", R("<row><c r='A1' s='0' t='n'/></row>", part))), false, 12, true);
        Large("many cells.ods", Zip(("content.xml", "<table:table><table:table-row>" + R("<table:table-cell table:number-columns-repeated='99999999'><text:p>1</text:p></table:table-cell>", 2_000_000) + "</table:table-row></table:table>")), true); Large("many rows.ods", Zip(("content.xml", "<table:table><table:table-row table:number-rows-repeated='99999999'><table:table-cell><text:p>1</text:p></table:table-cell></table:table-row></table:table>")), true); Large("empty rows.ods", Zip(("content.xml", "<table:table>" + R("<table:table-row table:number-rows-repeated='99999999'><table:table-cell table:number-columns-repeated='99999999'/></table:table-row>", 2_000_000) + "<table:table-row><table:table-cell><text:p>1</text:p></table:table-cell></table:table-row></table:table>")), false);
        foreach (var x in new[] { "<p hidden>", "<tr><td>", "<td><br>", "<semantics><annotation>", "<a b c d e>" }) Large("deep " + new string(x.Where(char.IsLetter).ToArray()) + ".html", B("<p>start</p><table><tr>" + R(x, x == "<td><br>" ? part : part / 4)), x == "<td><br>", 6);
        var good = Docx(P("words")); for (var i = 0; i < good.Length - 4; i++) if (BitConverter.ToInt32(good, i) == 0x02014B50) BitConverter.GetBytes(-2).CopyTo(good, i + 24); Large("liar.docx", good, false, 1);
    }

    /// <summary>The samples of the previews once more, cut and changed: nothing thrown, nothing slow, and a preview stays the same while others copy.</summary>
    static void TestWholeTraps()
    {
        var d = Tests.Dir("sheets"); var all = Directory.GetFiles(d).Where(f => Reader.HasText(f) && new FileInfo(f).Length < 100000).ToList(); var clock = new Stopwatch(); var chance = new Random(9); Tests.Check(all.Count > 40, "samples to try: " + all.Count);
        void Try(string f) { clock.Restart(); try { var t = Reader.Whole(f, out var cut); Tests.Check(t == null ? !cut : t.Length <= Copy.Letters && t.Trim() != "" && !t.Contains('\r'), "what " + f + " says"); } catch (Exception e) { Tests.Check(false, f + " throws " + e.Message); } Tests.Check(clock.ElapsedMilliseconds < 1500, $"{Path.GetFileName(f)} takes {clock.ElapsedMilliseconds} ms"); }
        foreach (var f in all) { Try(f); if (Path.GetFileName(f).StartsWith("slow")) continue; var b = File.ReadAllBytes(f); for (var n = 0; n < 6 && b.Length > 0; n++) { var c = n < 3 ? b.Take(chance.Next(b.Length)).ToArray() : (byte[])b.Clone(); if (n >= 3) for (var k = 0; k < 4; k++) c[chance.Next(c.Length)] = (byte)chance.Next(256); Try(Save("broken" + Path.GetExtension(f), c)); } }
        var small = all.ToDictionary(f => f, f => (Say(Reader.Read(f)), Reader.Whole(f, out _))); Parallel.ForEach(all.Concat(all).Concat(all), f => { if (Reader.Whole(f, out _) != small[f].Item2 || Say(Reader.Read(f)) != small[f].Item1) Tests.Check(false, "the same from several threads: " + f); });
        var secret = Save("secret.txt", "TOP SECRET"); Tests.Check(!All(Save("entity.docx", Zip(("word/document.xml", "<!DOCTYPE r [<!ENTITY x SYSTEM \"" + new Uri(secret) + "\">]><r><w:p><w:t>seen &x;</w:t></w:p></r>")))).Contains("TOP"), "an entity is not followed");
    }
}
