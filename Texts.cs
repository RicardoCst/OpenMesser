// The program's texts in other languages. The English text in the code is the key; every other language is one
// file, lang/<code>.json, which is found by itself: a new language needs no change here. See LANGUAGES.md.
// No user interface here. C# 5 / .NET 4. GPL-3.0.
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using System.Text.RegularExpressions;

namespace ZoneTool
{
	internal class Language
	{
		public string Code = "", Name = "", Path = "";
		public Dictionary<string, string> Texts = new Dictionary<string, string>(StringComparer.Ordinal);

		public override string ToString() { return this.Name; }
	}

	internal static class Txt
	{
		public static readonly Language English = new Language { Code = "en", Name = "English" };

		// English first, the others by name.
		public static List<Language> All = new List<Language> { English };

		// Files that couldn't be read, for the log.
		public static string Problems = "";

		private static volatile Language now = English;

		public static Language Current { get { return now; } }

		// lang/ next to the program, then lang/ in the user's data folder: a file there wins.
		public static void Load() { Load(new string[] { Path.Combine(Plat.AppDir, "lang"), Path.Combine(Plat.DataDir, "lang") }); }

		public static void Load(string[] dirs)
		{
			List<Language> l = new List<Language>();
			StringBuilder bad = new StringBuilder();
			foreach (string d in dirs)
			{
				if (!Directory.Exists(d)) { continue; }
				foreach (string f in Directory.GetFiles(d, "*.json"))
				{
					string code = Path.GetFileNameWithoutExtension(f).ToLowerInvariant();
					// template.json and the like are not languages.
					if (!Regex.IsMatch(code, "^[a-z]{2,3}(-[a-z0-9]+)*$") || code == "en") { continue; }
					try
					{
						Language x = Read(f, code);
						l.RemoveAll(delegate(Language o) { return o.Code == code; });
						l.Add(x);
					}
					catch (Exception ex) { bad.Append((bad.Length > 0) ? "; " : "").Append(Path.GetFileName(f) + ": " + ex.Message); }
				}
			}
			l.Sort(delegate(Language a, Language b) { return string.Compare(a.Name, b.Name, StringComparison.OrdinalIgnoreCase); });
			l.Insert(0, English);
			All = l;
			Problems = bad.ToString();
			Use(now.Code);
		}

		private static Language Read(string file, string code)
		{
			Language r = new Language { Code = code, Name = code, Path = file };
			// Mono drops spaces at the ends of a key, and here they count: put a mark there while it reads.
			string json = Regex.Replace(File.ReadAllText(file, Encoding.UTF8), "\"((?:\\\\.|[^\"\\\\])*)\"(\\s*:)?", delegate(Match m) { return m.Groups[2].Success ? "\"|" + m.Groups[1].Value + "|\":" : m.Value; });
			foreach (KeyValuePair<string, object> e in Json.Parse(json))
			{
				string s = e.Value as string, key = e.Key.Substring(1, e.Key.Length - 2);
				if (string.IsNullOrEmpty(s)) { continue; }
				if (key == "language") { r.Name = s; }
				else { r.Texts[key] = s; }
			}
			return r;
		}

		public static Language Find(string code) { return All.Find(delegate(Language x) { return string.Equals(x.Code, code, StringComparison.OrdinalIgnoreCase); }); }

		public static void Use(string code) { now = Find(code) ?? English; }

		// The language of Windows when there is a file for it, else English.
		public static string OfSystem()
		{
			CultureInfo c = CultureInfo.CurrentUICulture;
			return (Find(c.Name) ?? Find(c.TwoLetterISOLanguageName) ?? English).Code;
		}

		// A text without a translation stays English.
		public static string T(string english)
		{
			string s;
			return (english != null && now.Texts.TryGetValue(english, out s)) ? s : english;
		}

		// {0}, {1}... are filled in after translating, so a language can put them in another order.
		public static string F(string english, params object[] args)
		{
			string s = T(english);
			if (!ReferenceEquals(s, english))
			{
				// A mistake in a language file must not stop the program.
				try { return string.Format(s, args); } catch (FormatException) { }
			}
			return string.Format(english, args);
		}

		// A long text, translated line by line.
		public static string Lines(string english)
		{
			string[] l = english.Split('\n');
			for (int i = 0; i < l.Length; i++) { l[i] = T(l[i]); }
			return string.Join("\n", l);
		}

		public static string[] Each(string[] english) { return Array.ConvertAll(english, T); }

		// The name of a control unit: "Engine control unit, CMM type J34P". Only the part before the comma is
		// words; units that share an address are joined with "or".
		public static string Unit(string name)
		{
			if (string.IsNullOrEmpty(name) || now == English) { return name; }
			string whole = T(name);
			if (!ReferenceEquals(whole, name)) { return whole; }
			// A comma between brackets belongs to the words: "Head unit (radio, phone, navigation)".
			string head = Regex.Match(name, @"^(\([^)]*\)|[^,(])*").Value;
			string tail = name.Substring(head.Length);
			// What MainList.cs adds.
			Match many = Regex.Match(head, @"^(.*) \((\d+) types\)$");
			if (many.Success) { head = many.Groups[1].Value; }
			tail = tail.Replace(", older electronics", T(", older electronics"));
			tail = Regex.Replace(tail, ", address (\\w+)$", delegate(Match m) { return F(", address {0}", m.Groups[1].Value); });
			return string.Join(T(" or "), Each(head.Split(new string[] { " or " }, StringSplitOptions.None))) + (many.Success ? F(" ({0} types)", many.Groups[2].Value) : "") + tail;
		}
	}
}
