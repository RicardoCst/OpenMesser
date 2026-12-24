// Reads any module of any car with the texts of the car packs (CarPack.cs): one module again and again, or
// the whole car once. Only sends reads (21, 22, 1A, 17, 19, 35, 01) and opens and closes sessions.
// C# 5 / .NET 4. GPL-3.0.
using System;
using System.Collections.Generic;
using System.Text;

namespace ZoneTool
{
	// What the window asks for.
	internal class CarJob
	{
		public CarModule Module;         // null = the whole car
		public bool WithValues;          // whole car: also read every record
		public bool Search;              // whole car: also try the addresses of equipment other PSA cars have
	}

	// Who answered at an address.
	internal class CarUnit
	{
		public CarModule Module;         // the texts used
		public CarLayout Layout;
		public List<CarModule> Maybe = new List<CarModule>();   // every module it could be
		public bool Answered;
		public bool Known;               // the part number is in the pack
		public bool Extra;               // found by searching: not in the list of this car
		public bool Uds;                 // newer protocol (22, 19) instead of KWP (21, 17)
		public string Part = "";
		public List<string> PartCars;    // codes of the cars this part number is used in; null = not known
		public string Note = "";
		public byte[] Rec80;
		public Dictionary<string, byte[]> Ident = new Dictionary<string, byte[]>();   // records read to identify it
		public CarFaults Faults;
		public string FaultsRaw = "";

		// The pack's name for this address is only a guess: nothing it sent says what it is.
		public bool Unsure { get { return !this.Known && this.Part.Length == 0 && !this.Module.Other && this.Module.Tx != "752"; } }
		public Dictionary<int, Dictionary<int, List<int>>> Tables;   // BSI: its own parameter tables by root
		public Dictionary<string, MappedLayout> Mapped = new Dictionary<string, MappedLayout>();
		public Dictionary<string, byte[]> Data = new Dictionary<string, byte[]>();
		public List<string> Refused = new List<string>();

		// The records of the layout this module's protocol can read.
		public List<string> Order() { return this.Layout.Order.FindAll(delegate(string r) { return Records.IsUds(r) == this.Uds; }); }

		public static string PartText(string part)
		{
			if (part.Length == 10) { return part.Substring(0, 2) + " " + part.Substring(2, 3) + " " + part.Substring(5, 3) + " " + part.Substring(8); }
			return part;
		}

		public string Who()
		{
			if (this.Unsure) { return Txt.F("Unidentified unit at address {0} (in this model that is usually: {1})", this.Module.Tx, this.Module.Name); }
			string p = (this.Part.Length > 0) ? Txt.F("part {0}", PartText(this.Part)) : Txt.T("part number not read");
			string tail;
			if (this.Module.Home == null) { tail = this.Known ? "" : (this.Part.Length > 0) ? Txt.T(" (part number not in the open data)") : ""; }
			else { tail = this.Module.Other ? Txt.T(" (equipment of other PSA cars, not in this car's pack)") : this.Known ? "" : (this.Module.Source.Length > 0) ? Txt.T(" (part number not in the pack)") : Txt.T(" (part number not in this car's pack)"); }
			return this.Module.Name + ", " + p + tail;
		}
	}

	internal class CarEvent
	{
		public DateTime At = DateTime.Now;
		public CarJob Job;
		public CarUnit Unit;             // set when a module was identified, or (whole car) finished
		public string Record;            // set when a record was read
		public byte[] Data;
		public MappedLayout Layout;
		public string Text = "";
		public bool Done;
	}

	// An open conversation with one module.
	internal class CarLink
	{
		public string Close = "";        // the command that ends it; "" = none needed
		public string OpenedWith = "";
		public bool Uds;
	}

	// The conversations every reader needs: open, who are you, fault codes, records. Knows no window and no thread.
	internal class CarTalk
	{
		private readonly ITransport tr;

		// Wait for a module that may not be there. A module that is there answers within 50 ms or asks for more time.
		public int OpenMs = 500;
		public Func<bool> Stopping = delegate() { return false; };

		public CarTalk(ITransport tr) { this.tr = tr; }

		// Units that stayed busy: they are asked once from then on, or a scan would wait for them at every question.
		private readonly HashSet<string> stuck = new HashSet<string>();
		private string at = "";
		public int BusyMs = 200;

		// The last read was answered with a refusal, so the unit is still there. "" = it wasn't.
		public string Refusal = "";

		private string Ask(string cmd, string[] tokens, int ms)
		{
			string a = ProtocolCore.Ask(this.tr, cmd, tokens, ms, (this.stuck.Contains(this.at) || this.Stopping()) ? 1 : ProtocolCore.BusyTries, this.BusyMs);
			if (ProtocolCore.Busy(a, cmd)) { this.stuck.Add(this.at); }
			else if (a.Length > 0) { this.stuck.Remove(this.at); }
			return a;
		}

		public void Select(CarModule m) { this.tr.SelectEcu(m.Tx, m.Rx); this.at = m.Address; }

		// null = nobody answered.
		public CarLink Open(CarModule m) { return this.Open(m, m.Open, this.OpenMs); }

		public CarLink Open(CarModule m, List<string> commands, int ms)
		{
			this.Select(m);
			CarLink refused = null;
			for (int i = 0; i < commands.Count && i < 3; i++)
			{
				string cmd = commands[i];
				// Silence to the first command nearly always means nobody is there: wait less for the others.
				string a = this.Ask(cmd, null, (i == 0 || refused != null) ? ms : Math.Max(200, ms / 2));
				if (cmd == "0100") { return (Hex.Find(a, "4100") >= 0) ? new CarLink { Uds = true } : null; }
				if (cmd == "1003" && Hex.Find(a, "5003") >= 0) { return new CarLink { Close = "1001", OpenedWith = cmd, Uds = true }; }
				if (cmd == "10C0" && Hex.Find(a, "50C0") >= 0) { return new CarLink { Close = "1081", OpenedWith = cmd }; }
				if (cmd == "81" && Hex.Find(a, "C1") >= 0) { return new CarLink { Close = "82", OpenedWith = cmd }; }
				// It is there but wants no session: most records can still be read.
				if (refused == null && Hex.Find(a, "7F") >= 0) { refused = new CarLink { Uds = !m.SpeaksKwp }; }
				if (this.Stopping()) { break; }
			}
			return refused;
		}

		public void Close(CarLink l) { if (l != null && l.Close.Length > 0) { this.tr.Send(l.Close, null, 300); } }

		// null = refused or no answer.
		public byte[] Read(string record, int ms)
		{
			string ok = Records.Ok(record), no = "7F" + Records.Request(record).Substring(0, 2);
			string a = this.Ask(Records.Request(record), new string[] { ok, no }, ms);
			int found = Hex.Find(a, ok), refused = Hex.Find(a, no);
			this.Refusal = (found < 0 && refused >= 0 && a.Length >= 6 && !a.EndsWith("78")) ? a.Substring(a.Length - 6) : "";
			string s = (found < 0) ? null : a.Substring(found + ok.Length);
			try { return string.IsNullOrEmpty(s) ? null : Hex.ToBytes(s); } catch (FormatException) { return null; }
		}

		// Some units give measurements only in a diagnostic session (10C0), and open the line with 81 before that.
		// Called when a unit opened with 81 refuses a live record. True when the session opened: ask again.
		public bool Deeper(CarLink l, CarModule m)
		{
			if (l == null || l.Uds || l.OpenedWith != "81" || this.Refusal.Length != 6) { return false; }
			string why = this.Refusal.Substring(4);
			if (why != "11" && why != "12" && why != "22" && why != "31" && why != "7E" && why != "7F" && why != "80") { return false; }
			// Once for each conversation, whatever the answer is.
			l.OpenedWith = "81 10C0";
			if (Hex.Find(this.Ask("10C0", null, this.OpenMs), "50C0") < 0) { return false; }
			l.Close = "1081";
			return true;
		}

		private byte[] IdentRecord(CarUnit u, string record)
		{
			byte[] d;
			if (!u.Ident.TryGetValue(record, out d)) { u.Ident[record] = d = this.Read(record, 1500); }
			return d;
		}

		public CarUnit Identify(CarModule asked, bool uds, CarPack pack)
		{
			CarUnit u = new CarUnit { Module = asked, Answered = true, Uds = uds, Maybe = pack.At(asked, uds) };
			u.Extra = !pack.Modules.Exists(delegate(CarModule m) { return m.Address == asked.Address; });
			string main = uds ? "F080" : "80";
			// The additive pump keeps its part number in D0.
			bool inD0 = asked.Home != null && asked.Default.Records.ContainsKey("D0") && !asked.Default.Records.ContainsKey("80");
			u.Rec80 = this.IdentRecord(u, main);
			u.Part = Guess(u.Rec80);
			if (u.Part.Length == 0 && inD0)
			{
				u.Rec80 = this.IdentRecord(u, "D0");
				u.Part = CarPack.PartOf(u.Rec80);
			}
			CarModule own = uds ? null : pack.Identify(asked.Tx, u.Rec80);
			this.ByOpenData(u, asked, own != null);
			if (own != null)
			{
				u.Module = own;
				u.Known = true;
				u.Maybe = new List<CarModule> { own };
				u.Layout = own.ByPart(u.Rec80);
			}
			else if (!u.Known)
			{
				// Asked for by name: believe it. Asked for by address: only when there is one candidate.
				if (asked.Other && u.Maybe.Count > 0) { u.Module = (u.Maybe.Count == 1) ? u.Maybe[0] : asked; }
				else if (!asked.Other && asked.Home == null) { u.Maybe = new List<CarModule> { asked }; }
				u.Layout = u.Module.Default;
				if (u.Module.Home != null && u.Module.Layouts.Count > 1) { u.Note = Txt.F("The pack has {0} layouts for this module and doesn't list this part number, so the newest one is used.", u.Module.Layouts.Count); }
				else if (u.Module.Listed) { u.Note = Txt.T("The open data doesn't list this part number. The names and scales of its most general version are used, so some values may be wrong."); }
			}
			if (u.Module.Source.Length > 0) { u.Note = (u.Module.Source + " " + u.Note).Trim(); }
			if (u.Module.Other) { u.Note = (u.Maybe.Count > 1) ? Txt.T("Several types fit this address and the part number doesn't say which one it is, so its values can't be shown.") : Txt.T("Only its address and name are known, so its values can't be shown."); }
			return u;
		}

		// "9664180580", from the places PSA puts it; "" when there is none.
		private static string Guess(byte[] rec)
		{
			string p = CarPack.PartOf(rec);
			if (p.Length > 0 || rec == null) { return p; }
			foreach (int at in new int[] { 7, 18 })
			{
				if (rec.Length < at + 5) { continue; }
				byte[] b = new byte[5];
				Array.Copy(rec, at, b, 0, 5);
				p = CarPack.PartOf(b);
				if (p.StartsWith("9")) { return p; }
			}
			return "";
		}

		// Looks the unit up in the open data's list of part numbers. With "own" only the cars are filled in.
		private void ByOpenData(CarUnit u, CarModule asked, bool own)
		{
			foreach (PartPlace f in Ecus.FormsAt(asked.Address, u.Uds))
			{
				string part = f.Cut(this.IdentRecord(u, f.Record));
				List<CarModule> fit = new List<CarModule>();
				List<string> cars = new List<string>();
				foreach (Ecus.Part p in Ecus.ByPart(part))
				{
					CarModule m = Ecus.All[p.Unit];
					if (m.Address != asked.Address || m.Form != f) { continue; }
					if (!fit.Contains(m)) { fit.Add(m); }
					foreach (string c in p.Cars) { if (!cars.Contains(c)) { cars.Add(c); } }
				}
				if (fit.Count == 0) { continue; }
				u.PartCars = cars;
				if (own) { return; }
				u.Known = true;
				// The same part number can be listed under two types: prefer the one this car is known to have.
				List<CarModule> here = fit.FindAll(delegate(CarModule m) { return u.Maybe.Contains(m); });
				u.Maybe = (here.Count > 0) ? here : fit;
				if (u.Maybe.Contains(asked)) { u.Maybe = new List<CarModule> { asked }; }
				u.Module = u.Maybe[0];
				u.Layout = u.Module.ByPart(part) ?? u.Module.Default;
				if (u.Part.Length == 0) { u.Part = part; }
				return;
			}
		}

		public void ReadFaults(CarUnit u, CarPack pack)
		{
			CarFaults all = null;
			List<string> raw = new List<string>();
			if (u.Uds)
			{
				// 0C = confirmed or not confirmed yet. A few modules only know the full mask.
				foreach (string cmd in new string[] { "19020C", "1902FF" })
				{
					string a = this.Ask(cmd, null, 2500);
					raw.Add((a.Length == 0) ? Txt.T("(no answer)") : a);
					all = pack.ReadFaults(u.Maybe, (Hex.Find(a, "5902") >= 0) ? a.Substring(Hex.Find(a, "5902")) : (Hex.Find(a, "7F19") >= 0) ? a.Substring(a.LastIndexOf("7F19", StringComparison.Ordinal)) : "");
					if (all.Answered || a.Length == 0) { break; }
				}
				u.Faults = all;
				u.FaultsRaw = string.Join(" | ", raw.ToArray());
				return;
			}
			// 17FF00 = all codes; 17FFFF = the rest, for modules that need more than one answer.
			for (int i = 0; i < 8 && !this.Stopping(); i++)
			{
				string a = this.Ask((i == 0) ? "17FF00" : "17FFFF", null, 1500);
				if (i == 0 || Hex.Find(a, "57") >= 0) { raw.Add((a.Length == 0) ? Txt.T("(no answer)") : a); }
				CarFaults f = pack.ReadFaults(u.Maybe, a);
				if (i == 0) { all = f; if (f.List.Count == 0) { break; } continue; }
				int before = all.List.Count;
				foreach (CarFault x in f.List)
				{
					if (!all.List.Exists(delegate(CarFault y) { return y.Code == x.Code && y.Status == x.Status; })) { all.List.Add(x); }
				}
				if (all.List.Count == before) { break; }
				if (all.Doubt.Length == 0) { all.Doubt = f.Doubt; }
			}
			u.Faults = all ?? new CarFaults();
			u.FaultsRaw = string.Join(" | ", raw.ToArray());
		}

		// The BSI packs most records in the order of its own table, so that has to be read first.
		public MappedLayout LayoutOf(CarUnit u, string record)
		{
			if (!u.Layout.Records[record].Exists(delegate(CarValue v) { return v.Index >= 0; })) { return null; }
			MappedLayout lay;
			if (u.Mapped.TryGetValue(record, out lay)) { return lay; }
			if (u.Tables == null) { u.Tables = new Dictionary<int, Dictionary<int, List<int>>>(); }
			int root = Convert.ToInt32(record.Substring(0, 1), 16);
			Dictionary<int, List<int>> t;
			if (!u.Tables.TryGetValue(root, out t))
			{
				t = MappedLayout.ReadTable(delegate(string c) { return this.Ask(c, null, 1500); }, record.Substring(0, 1) + "0");
				u.Tables[root] = t;
			}
			List<int> present;
			lay = t.TryGetValue(Convert.ToInt32(record.Substring(1), 16), out present) ? CarPack.BsiLayout(record, present, u.Layout.Records[record]) : null;
			u.Mapped[record] = lay;
			return lay;
		}
	}

	internal class CarReader : LiveReader<CarEvent>
	{
		private readonly CarPack pack;
		private readonly CarTalk talk;
		private CarJob next;
		private CarJob job;

		public int OpenMs { set { this.talk.OpenMs = value; } }
		public int RetryMs = 1000;

		public CarReader(ITransport tr) : this(tr, Cars.Current) { }

		public CarReader(ITransport tr, CarPack pack) : base(tr, "", "", "")
		{
			this.PauseMs = 5;
			this.pack = pack;
			this.talk = new CarTalk(tr) { Stopping = delegate() { return this.Stopping; } };
		}

		public void Ask(CarJob j) { lock (this.Gate) { this.next = j; } }

		private bool Asked { get { lock (this.Gate) { return this.next != null; } } }

		private bool Leave { get { return this.Stopping || this.Asked; } }

		private void Tell(CarEvent e) { e.Job = this.job; this.Add(e); }

		protected override string Work()
		{
			while (!this.Stopping)
			{
				lock (this.Gate) { this.job = this.next; this.next = null; }
				if (this.job == null) { this.Pause(30); continue; }
				if (this.job.Module == null) { this.WholeCar(); }
				else { this.OneModule(); }
			}
			return "";
		}

		private bool ReadRecord(CarUnit u, string record, int ms, CarLink link)
		{
			MappedLayout lay = this.talk.LayoutOf(u, record);
			DateTime at = DateTime.Now;
			byte[] d = this.talk.Read(record, ms);
			if (d == null && u.Module.Moves(record) && this.talk.Deeper(link, u.Module)) { d = this.talk.Read(record, ms); }
			if (d == null) { return false; }
			u.Data[record] = d;
			this.Tell(new CarEvent { At = at, Record = record, Data = d, Layout = lay, Unit = u });
			return true;
		}

		// ---------------- jobs ----------------

		private void OneModule()
		{
			CarLink link = this.talk.Open(this.job.Module);
			if (link == null)
			{
				this.Tell(new CarEvent { Done = true, Text = Txt.F("{0} doesn't answer. Is the ignition on? Your car may not have this module.", this.job.Module.Name) });
				return;
			}
			try
			{
				CarUnit u = this.talk.Identify(this.job.Module, link.Uds, this.pack);
				this.talk.ReadFaults(u, this.pack);
				this.Tell(new CarEvent { Unit = u });
				List<string> again = new List<string>();
				foreach (string rec in u.Order())
				{
					if (this.Leave) { return; }
					if (!this.ReadRecord(u, rec, 1500, link)) { u.Refused.Add(rec); }
					else if (u.Module.Moves(rec)) { again.Add(rec); }
				}
				this.Tell(new CarEvent { Text = Txt.T("All records read once."), Done = again.Count == 0 });
				int misses = 0;
				while (again.Count > 0 && !this.Leave)
				{
					foreach (string rec in again)
					{
						if (this.Leave) { return; }
						if (this.ReadRecord(u, rec, 400, link)) { misses = 0; }
						else { misses++; }
						this.Pause(this.PauseMs);
						if (misses < 3) { continue; }
						// It may have dropped the session when the ignition went off: try to get it back for a while.
						CarLink back = null;
						for (int i = 0; i < 8 && back == null && !this.Leave; i++)
						{
							if (i > 0) { this.Pause(this.RetryMs); }
							back = this.talk.Open(this.job.Module);
						}
						if (this.Leave) { return; }
						if (back == null) { this.Tell(new CarEvent { Done = true, Text = Txt.F("{0} stopped answering.", u.Module.Name) }); return; }
						link = back;
						misses = 0;
					}
				}
			}
			finally { this.talk.Close(link); }
		}

		private void WholeCar()
		{
			List<string> done = new List<string>();
			List<CarModule> ask = new List<CarModule>(this.pack.Modules);
			int own = ask.Count;
			// Of some cars only the name and the VIN are known.
			if (this.job.Search || this.pack.Any || own == 0) { ask.AddRange(this.pack.SearchList()); }
			// Which protocol this car uses isn't settled until something answered.
			for (int n = 0; n < ask.Count; n++)
			{
				CarModule m = ask[n];
				if (this.Leave) { return; }
				if (done.Contains(m.Address)) { continue; }
				done.Add(m.Address);
				this.Tell(new CarEvent { Text = ((n >= own) ? Txt.T("Searching for other equipment: ") : Txt.T("Asking: ")) + m.Name });
				CarUnit u;
				// Open data: an address can hold units of both protocols, so ask for the address, not for the unit.
				CarModule at = (m.Home != null) ? m : Ecus.AddressOf(m);
				CarLink link = this.talk.Open(at);
				if (link == null)
				{
					u = new CarUnit { Module = at, Extra = n >= own };
					u.Maybe = (n < own) ? this.pack.Modules.FindAll(delegate(CarModule x) { return x.Address == m.Address; }) : new List<CarModule> { at };
				}
				else
				{
					try
					{
						u = this.talk.Identify(at, link.Uds, this.pack);
						this.talk.ReadFaults(u, this.pack);
						// Which engine it is decides what the values mean: don't guess.
						if (this.job.WithValues && u.Maybe.Count == 1)
						{
							foreach (string rec in u.Order())
							{
								if (this.Leave) { return; }
								if (!this.ReadRecord(u, rec, 1500, link)) { u.Refused.Add(rec); }
							}
						}
					}
					finally { this.talk.Close(link); }
				}
				if (!this.Stopping) { this.Tell(new CarEvent { Unit = u }); }
			}
			this.Tell(new CarEvent { Done = true, Text = Txt.T("Finished.") });
		}
	}
}
