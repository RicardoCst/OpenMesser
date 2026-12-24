// Turns what was read into plain text: one module, or the full scan of a car. No window, no cable.
// C# 5 / .NET 4. GPL-3.0.
using System;
using System.Collections.Generic;
using System.Text;
using System.Text.RegularExpressions;

namespace ZoneTool
{
	internal static class CarReport
	{
		public static string Faults(CarUnit u)
		{
			StringBuilder sb = new StringBuilder();
			if (u.Faults.List.Count == 0) { sb.AppendLine((u.Faults.Doubt.Length > 0) ? u.Faults.Doubt : "No fault codes stored."); }
			foreach (CarFault f in u.Faults.List) { sb.AppendLine(f.Line()); }
			if (u.Faults.List.Count > 0 && u.Faults.Doubt.Length > 0) { sb.AppendLine(u.Faults.Doubt); }
			if (u.Faults.List.Count > 0 || u.Faults.Doubt.Length > 0) { sb.AppendLine("Raw answer: " + u.FaultsRaw); }
			return sb.ToString();
		}

		// Values of the BSI that are in its table without anybody knowing a name for them.
		public static List<CarValue> Unnamed(List<CarValue> named, MappedLayout lay)
		{
			List<CarValue> r = new List<CarValue>();
			if (lay == null) { return r; }
			foreach (MappedLayout.Item it in lay.Items)
			{
				int i = it.Param.Index;
				if (named.Exists(delegate(CarValue v) { return v.Index == i; })) { continue; }
				r.Add(new CarValue { Name = "Unnamed value " + i, Group = "No name known", Index = i, Bits = it.Param.Len, Kind = (it.Param.Len < 8) ? 'n' : 'h' });
			}
			return r;
		}

		public static string Values(CarUnit u)
		{
			StringBuilder sb = new StringBuilder();
			foreach (string rec in u.Order())
			{
				byte[] d;
				if (!u.Data.TryGetValue(rec, out d)) { continue; }
				MappedLayout lay;
				u.Mapped.TryGetValue(rec, out lay);
				sb.AppendLine("  Record " + rec + ": " + Hex.ToStr(d, d.Length));
				List<CarValue> vals = new List<CarValue>(u.Layout.Records[rec]);
				vals.AddRange(Unnamed(vals, lay));
				foreach (CarValue v in vals)
				{
					byte[] c = v.Cut(d, lay);
					if (c != null) { sb.AppendLine("    " + v.Name + ": " + v.Text(c)); }
				}
			}
			if (u.Refused.Count > 0) { sb.AppendLine("  Not given by this module: " + string.Join(", ", u.Refused.ToArray())); }
			return sb.ToString();
		}

		// ---------------- full scan ----------------

		// What a fault in this unit means for driving. 0 = look at it before you drive.
		private class System_ { public string Name; public int Rank; }

		private static System_ SystemOf(CarModule m)
		{
			string n = m.Node;
			// One-file packs don't name the kind of unit, but PSA uses the same addresses for it everywhere.
			if (m.Home != null || n.Length == 0)
			{
				switch (m.Tx)
				{
					case "6AD": n = "ABS"; break;
					case "744": n = "RBG"; break;
					case "6B5": n = "DAE"; break;
					case "6B3": n = "FSE"; break;
					case "6A8": n = "CMM"; break;
					case "6A9": n = "BVA"; break;
					case "6AF": n = "DSG"; break;
					case "752": n = "BSI"; break;
				}
			}
			switch (n)
			{
				case "ABS": case "EBB": return new System_ { Name = "Brakes", Rank = 0 };
				case "DAE": case "AVE": return new System_ { Name = "Steering", Rank = 0 };
				case "FSE": return new System_ { Name = "Parking brake", Rank = 0 };
				case "RBG": return new System_ { Name = "Airbags and seat belts", Rank = 1 };
				case "TBMU": case "OBC": case "CMEL": case "PIU": return new System_ { Name = "Electric drive", Rank = 1 };
				case "CMM": return new System_ { Name = "Engine", Rank = 2 };
				case "BVA": return new System_ { Name = "Gearbox", Rank = 2 };
				case "DSG": return new System_ { Name = "Tyre pressure", Rank = 2 };
				case "BSI": return new System_ { Name = "Body electronics", Rank = 3 };
				default: return new System_ { Name = (m.Kind.Length > 0) ? m.Kind : m.Name, Rank = 4 };
			}
		}

		// A code about missing messages says something about the wiring or another module, not about this one.
		public static bool AboutMessages(CarFault f)
		{
			if (f.Code.Length == 6 && (f.Code.EndsWith("87") || f.Code.EndsWith("88"))) { return true; }
			if ((f.Standard || f.Code.Length == 6) && CarPack.Standard(f.Code.Substring(0, 4))[0] == 'U') { return true; }
			return Regex.IsMatch(f.Text, @"communicat|dialogue|\bmessages?\b|\bframe|\bmute\b|multiplex|CAN (network|bus|I/?S|LS|HS)", RegexOptions.IgnoreCase);
		}

		private static string When(CarFault f)
		{
			switch (f.Kind)
			{
				case "permanent": return "there now";
				case "intermittent": return "stored, not there at this moment";
				case "pending": return "seen, not confirmed yet";
				default: return "this module doesn't say if it is there now";
			}
		}

		private static string Count(int n, string one) { return n + " " + one + ((n == 1) ? "" : "s"); }

		private static string Plain(CarFault f) { return f.Number() + ": " + ((f.Text.Length > 0) ? f.Text : "no explanation known for this code") + " (" + When(f) + ")"; }

		// What to call a unit in a sentence.
		private static string Short(CarUnit u)
		{
			return (u.Maybe.Count > 1) ? Names(u.Maybe) : u.Unsure ? "Unidentified unit at " + u.Module.Tx : u.Module.Name;
		}

		private class Found { public CarUnit Unit; public CarFault Fault; public System_ System; }

		// id may be null: then only the pack that was used is named.
		public static string Car(List<CarUnit> units, bool finished, string source, CarPack pack, CarIdentity id) { return Car(units, finished, source, pack, id, DateTimeOffset.Now); }

		// when: the time of the reading, which for a recording isn't now.
		public static string Car(List<CarUnit> units, bool finished, string source, CarPack pack, CarIdentity id, DateTimeOffset when)
		{
			StringBuilder sb = new StringBuilder();
			List<CarUnit> there = units.FindAll(delegate(CarUnit u) { return u.Answered; });
			sb.AppendLine("FULL SCAN: " + pack.Title.ToUpperInvariant());
			sb.AppendLine(when.ToString("yyyy-MM-dd HH:mm") + ", " + source);
			if (id != null) { sb.AppendLine(id.Text()); }
			else if (pack.Any) { sb.AppendLine("The car wasn't recognised, so every known address was asked."); }
			CarPack by;
			string parts = CarRecognizer.FromParts(units, out by);
			// A VIN that is known for sure outweighs part numbers, which related models share.
			bool certain = id != null && id.Certainty == "certain" && id.Best.Pack == pack;
			if (by != null && !certain) { sb.AppendLine(parts + ((by != pack) ? " That is not the car that was picked: use Change car and scan again." : "")); }
			if (!finished) { sb.AppendLine("NOT FINISHED: modules further down the list were not asked."); }
			sb.AppendLine();

			List<Found> now = new List<Found>(), bus = new List<Found>();
			int codes = 0, active = 0, with = 0, unread = 0;
			foreach (CarUnit u in there)
			{
				if (u.Faults.List.Count > 0) { with++; }
				if (!u.Faults.Answered) { unread++; }
				foreach (CarFault f in u.Faults.List)
				{
					codes++;
					if (f.Kind == "permanent") { active++; }
					Found x = new Found { Unit = u, Fault = f, System = SystemOf(u.Module) };
					if (AboutMessages(f)) { bus.Add(x); }
					else if (f.Kind == "permanent" || (f.Kind.Length == 0 && x.System.Rank < 4)) { now.Add(x); }
				}
			}
			sb.AppendLine("IN SHORT");
			if (there.Count == 0) { sb.AppendLine("Nothing answered. Is the ignition on, and is the cable on the right pins?"); }
			else if (codes == 0)
			{
				sb.AppendLine(Count(there.Count, "module") + " answered. " + ((unread == 0) ? "None of them has a fault code." : (there.Count - unread) + " of them " + ((there.Count - unread == 1) ? "has" : "have") + " no fault codes."));
				if (unread > 0) { sb.AppendLine(Count(unread, "module") + " didn't give a list of codes, so it isn't known whether " + ((unread == 1) ? "it has" : "they have") + " any."); }
			}
			else
			{
				sb.AppendLine(Count(there.Count, "module") + " answered, " + with + " of them with fault codes: " + Count(codes, "code") + ", " + ((active == 0) ? "none that a module says is there now." : active + " of them there now."));
				if (unread > 0) { sb.AppendLine(Count(unread, "module") + " didn't give a list of codes, so it isn't known whether " + ((unread == 1) ? "it has" : "they have") + " any."); }
			}
			sb.AppendLine();

			if (now.Count > 0)
			{
				sb.AppendLine("LOOK AT THESE FIRST");
				List<Found> sorted = new List<Found>();
				for (int r = 0; r <= 4; r++)
				{
					foreach (bool sure in new bool[] { true, false }) { foreach (Found f in now) { if (f.System.Rank == r && (f.Fault.Kind == "permanent") == sure) { sorted.Add(f); } } }
				}
				for (int i = 0; i < sorted.Count && i < 8; i++) { sb.AppendLine((i + 1) + ". " + sorted[i].System.Name + ": " + Plain(sorted[i].Fault)); }
				if (sorted.Count > 8) { sb.AppendLine("and " + (sorted.Count - 8) + " more, see below."); }
				if (sorted[0].System.Rank == 0) { sb.AppendLine("Have the brakes, steering or parking brake checked before you drive."); }
				sb.AppendLine();
			}
			if (bus.Count > 0)
			{
				sb.AppendLine("MODULES THAT MISSED EACH OTHER'S MESSAGES");
				sb.AppendLine("One dead module, a weak battery or one bad connection can cause many of these. They also appear after a module was unplugged.");
				foreach (Found f in bus) { sb.AppendLine("- " + Short(f.Unit) + ": " + Plain(f.Fault)); }
				sb.AppendLine();
			}

			// Modules with codes first: that is what people look for.
			// Those that gave no list come next: that isn't the same as having no codes.
			foreach (int part in new int[] { 0, 1, 2 })
			{
				bool faulty = part == 0;
				List<CarUnit> l = there.FindAll(delegate(CarUnit u) { return ((u.Faults.List.Count > 0) ? 0 : u.Faults.Answered ? 2 : 1) == part; });
				if (l.Count == 0) { continue; }
				sb.AppendLine(faulty ? "ALL CODES, MODULE BY MODULE" : (part == 1) ? "FAULT CODES NOT KNOWN" : "NO FAULT CODES");
				foreach (CarUnit u in l)
				{
					sb.AppendLine((u.Maybe.Count > 1) ? "Address " + u.Module.Tx + ", " + Names(u.Maybe) + ", part " + ((u.Part.Length > 0) ? CarUnit.PartText(u.Part) : "number not read") : u.Who());
					if (faulty || u.Faults.Doubt.Length > 0) { foreach (string x in Faults(u).Split('\n')) { if (x.Trim().Length > 0) { sb.AppendLine("  " + x.Trim('\r')); } } }
					if (u.Note.Length > 0) { sb.AppendLine("  " + u.Note); }
					if (u.Data.Count > 0) { sb.Append(Values(u)); }
				}
				sb.AppendLine();
			}

			List<string> silent = new List<string>();
			int others = 0, found = 0;
			foreach (CarUnit u in units)
			{
				if (u.Extra) { others++; if (u.Answered) { found++; } }
				else if (!u.Answered) { silent.Add(Names(u.Maybe)); }
			}
			if (silent.Count > 0)
			{
				sb.AppendLine("DID NOT ANSWER");
				sb.AppendLine("This model can have them. Yours may not, or they were asleep, or are on wires this cable doesn't reach: " + string.Join("; ", silent.ToArray()) + ".");
				sb.AppendLine();
			}
			if (others > 0)
			{
				sb.AppendLine("SEARCH FOR OTHER EQUIPMENT");
				sb.AppendLine(others + " other addresses tried, " + ((found == 0) ? "none answered." : found + " answered."));
				sb.AppendLine();
			}
			sb.AppendLine("WHAT THIS CAN'T TELL");
			sb.AppendLine("A code says what a module noticed, not which part to buy. Faults no module watches don't show up. Codes are read only: nothing was cleared or changed.");
			if (!pack.Private && there.Count > 0) { sb.AppendLine("The texts come from the open PSA-RE project and haven't been checked on every car."); }
			return sb.ToString();
		}

		private static string Names(List<CarModule> l)
		{
			List<string> n = new List<string>();
			foreach (CarModule m in l)
			{
				string t = (m.Home != null || m.Kind.Length == 0 || l.Count == 1) ? m.Name : m.Kind;
				if (!n.Contains(t)) { n.Add(t); }
			}
			return string.Join(" or ", n.ToArray());
		}
	}
}
