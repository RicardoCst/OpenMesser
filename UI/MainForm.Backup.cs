// Stellantis Config Messer - split out of the original single ZoneTool.cs (GPL-3.0).
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.IO;
using System.IO.Ports;
using System.Linq;
using System.Management;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Web.Script.Serialization;
using System.Windows.Forms;
namespace ZoneTool
{
	internal partial class MainForm
	{

		// Token: 0x0600008F RID: 143 RVA: 0x0000A014 File Offset: 0x00008214
		private string SafeVin()
		{
			string result;
			if (string.IsNullOrEmpty(this.vin))
			{
				result = "no_vin";
			}
			else
			{
				StringBuilder stringBuilder = new StringBuilder();
				foreach (char c in this.vin)
				{
					stringBuilder.Append(char.IsLetterOrDigit(c) ? c : '_');
				}
				result = stringBuilder.ToString();
			}
			return result;
		}

		// Token: 0x06000090 RID: 144 RVA: 0x0000A090 File Offset: 0x00008290
		private string SaveBackupRows(Module mod, List<KeyValuePair<string, string>> rows)
		{
			string text = Path.Combine(Plat.DataDir, "backup", this.SafeVin(), mod.Id);
			Directory.CreateDirectory(text);
			string stamp = DateTime.Now.ToString("yyyy-MM-dd_HHmmss");
			string text2 = Path.Combine(text, stamp + ".csv");
			// Two backups in the same second (e.g. a profile touching the same unit twice) used to
			// overwrite each other.
			for (int n = 2; File.Exists(text2); n++) { text2 = Path.Combine(text, stamp + "_" + n + ".csv"); }
			StringBuilder stringBuilder = new StringBuilder();
			stringBuilder.AppendLine(string.Concat(new string[]
			{
				"ECU;",
				mod.Id,
				" (",
				mod.Name,
				")"
			}));
			stringBuilder.AppendLine("VIN;" + this.vin);
			stringBuilder.AppendLine(string.Concat(new string[]
			{
				"Pair;>",
				mod.Tx,
				":",
				mod.Rx,
				";Key;",
				mod.Key
			}));
			stringBuilder.AppendLine("Timestamp;" + DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss"));
			stringBuilder.AppendLine("Zone;Hex");
			foreach (KeyValuePair<string, string> keyValuePair in rows)
			{
				stringBuilder.AppendLine(keyValuePair.Key + ";" + keyValuePair.Value);
			}
			File.WriteAllText(text2, stringBuilder.ToString(), new UTF8Encoding(false));
			return text2;
		}

		// Token: 0x06000091 RID: 145 RVA: 0x0000A248 File Offset: 0x00008448
		private string SaveBackup()
		{
			List<KeyValuePair<string, string>> list = new List<KeyValuePair<string, string>>();
			foreach (ZoneView zoneView in this.views)
			{
				list.Add(new KeyValuePair<string, string>(zoneView.Zone.Id, zoneView.OrigHex));
			}
			return this.SaveBackupRows(this.curMod, list);
		}

		// Manual on-demand save of the currently read config as a restorable CSV backup.
		private void SaveConfigManual()
		{
			bool fi = this.lang == "fi";
			if (this.views == null || this.views.Count == 0) { MessageBox.Show(fi ? "Lue ensin." : "Read first."); return; }
			try
			{
				string p = this.SaveBackup();
				this.L((fi ? "Konfiguraatio tallennettu: " : "Configuration saved: ") + p);
				MessageBox.Show((fi ? "Konfiguraatio tallennettu (palautettavissa Palauta-toiminnolla):\n\n" : "Configuration saved (restorable via Restore):\n\n") + p, fi ? "Tallennettu" : "Saved");
			}
			catch (Exception ex) { MessageBox.Show((fi ? "Tallennus ep\u00e4onnistui: " : "Save failed: ") + ex.Message); }
		}

		// ---- v1.11 write-path helpers --------------------------------------------------

		// Cached secured-zone list (2104) from the last read, and the module it belongs to.
		private List<string> securedIds = new List<string>();

		// Parse a 2104 secured-config payload (concatenated 2-byte zone IDs) into 4-char IDs.
		private List<string> SecuredIdsFromHex(string hex)
		{
			List<string> ids = new List<string>();
			if (string.IsNullOrEmpty(hex)) { return ids; }
			hex = hex.Replace(" ", "").ToUpper();
			for (int i = 0; i + 4 <= hex.Length; i += 4)
			{
				string id = hex.Substring(i, 4);
				if (id != "0000" && id != "FFFF" && !ids.Contains(id)) { ids.Add(id); }
			}
			return ids;
		}

		// Decoded field-level diff between a zone's current bytes and proposed new bytes.
		// Returns "field: old -> new" only for fields whose decoded meaning actually changes.
		private List<string> DecodeZoneDiff(ZoneView v, byte[] newBytes)
		{
			List<string> diffs = new List<string>();
			if (v == null || v.Zone == null || v.Zone.Fields == null) { return diffs; }
			int off = (this.curMod != null) ? this.curMod.ByteOffset : 0;
			foreach (Field f in v.Zone.Fields)
			{
				if (f.ByteStart + off >= v.Bytes.Length || f.ByteStart + off >= newBytes.Length) { continue; }
				string a = this.DecodeField(this.curMod, f, v.Bytes);
				string b = this.DecodeField(this.curMod, f, newBytes);
				if (a != b) { diffs.Add(f.L(this.lang) + ": " + a + " -> " + b); }
			}
			return diffs;
		}

		// Append one write to the persistent audit trail: logs\changelog_<VIN>.csv.
		private void AppendChangeLog(Module mod, string id, string oldHex, string newHex, string result)
		{
			try
			{
				string dir = Path.Combine(Plat.DataDir, "logs");
				Directory.CreateDirectory(dir);
				string path = Path.Combine(dir, "changelog_" + this.SafeVin() + ".csv");
				bool header = !File.Exists(path);
				StringBuilder sb = new StringBuilder();
				if (header) { sb.AppendLine("Timestamp;VIN;ECU;Zone;Old;New;Result"); }
				sb.AppendLine(string.Join(";", new string[]
				{
					DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss"),
					this.vin ?? "",
					(mod != null) ? mod.Id : "",
					id, oldHex, newHex, result
				}));
				File.AppendAllText(path, sb.ToString(), new UTF8Encoding(false));
			}
			catch { }
		}

		// Full-vehicle backup: read every shown ECU and save each to backup\<VIN>\<ECU>.
		private void DoBackupAll()
		{
			if (!this.Need()) { return; }
			bool fi = this.lang == "fi";
			List<Module> mods = (this.shown != null && this.shown.Count > 0) ? new List<Module>(this.shown) : new List<Module>(Data.Modules);
			if (mods.Count == 0) { MessageBox.Show(fi ? "Ei moduuleja." : "No modules."); return; }
			if (MessageBox.Show((fi ? "Luetaan ja varmuuskopioidaan kaikki " : "Read and back up all ") + mods.Count + (fi ? " moduulia. Voi kest\u00e4\u00e4. Jatketaanko?" : " modules. This can take a while. Continue?"), fi ? "Koko auton backup" : "Full-vehicle backup", MessageBoxButtons.YesNo, MessageBoxIcon.Question) != DialogResult.Yes) { return; }
			this.busy = true; this.SetButtons(false);
			new Thread(delegate()
			{
				int ok = 0; int tot = 0;
				foreach (Module m in mods)
				{
					tot++;
					this.Status(string.Concat(new object[] { "Backup ", tot, "/", mods.Count, "  ", m.Id }));
					try
					{
						string answer, note;
						string close = EcuSession.Open(this.trans, m, 1200, out answer);
						if (close == null) { this.L("SKIP " + m.Id + (fi ? " (ei vastaa)." : " (no answer).")); continue; }
						bool fits = EcuSession.Fit(this.trans, m, out note);
						if (note.Length > 0) { this.L(note); }
						if (!fits) { EcuSession.Close(this.trans, close); this.L("SKIP " + m.Id); continue; }
						List<KeyValuePair<string, string>> rows = new List<KeyValuePair<string, string>>();
						foreach (Zone z in m.Zones) { string hex = this.ReadZone(z.Id, 600); if (hex != null) { rows.Add(new KeyValuePair<string, string>(z.Id, hex)); } }
						EcuSession.Close(this.trans, close);
						if (rows.Count > 0) { string path = this.SaveBackupRows(m, rows); ok++; this.L("BACKUP " + m.Id + " -> " + rows.Count + (fi ? " zonea: " : " zones: ") + path); }
						else { this.L("SKIP " + m.Id + (fi ? " (0 zonea)." : " (0 zones).")); }
					}
					catch (Exception ex) { this.L(this.Er + " backup " + m.Id + ": " + ex.Message); }
				}
				this.BeginInvoke(new Action(delegate()
				{
					this.busy = false; this.SetButtons(true);
					MessageBox.Show((fi ? "Koko auton backup valmis: " : "Full-vehicle backup done: ") + ok + "/" + mods.Count + (fi ? " moduulia." : " modules."));
				}));
			}) { IsBackground = true }.Start();
		}

		// Secured / traceability panel: decode 2901 / C000 / 2104 / 2105 for the current ECU.
		private void ShowSecuredPanel()
		{
			if (!this.Need()) { return; }
			bool fi = this.lang == "fi";
			if (this.curMod == null || Module.IsKwp2004(this.curMod.Id)) { MessageBox.Show(fi ? "Vain UDS-ECU:t." : "UDS ECUs only."); return; }
			try
			{
				if (!this.OpenSession()) { return; }
				string z2901 = this.ReadZone("2901", 1200);
				string zC000 = this.ReadZone("C000", 1200);
				string z2104 = this.ReadZone("2104", 1500);
				string z2105 = this.ReadZone("2105", 1500);
				this.Tx("1001", 300);
				List<string> lines = new List<string>();
				lines.Add("ECU: " + this.curMod.Id + "  (" + this.curMod.Name + ")");
				if (!string.IsNullOrEmpty(this.vin)) { lines.Add("VIN: " + this.vin); }
				lines.Add("");
				lines.Add("2901 (traceability): " + (z2901 ?? "-"));
				lines.Add("C000 (write counter): " + (zC000 ?? "-"));
				lines.Add("");
				List<string> sec = this.SecuredIdsFromHex(z2104);
				lines.Add("2104 (secured list): " + sec.Count + (fi ? " zonea" : " zones"));
				lines.Add("   " + string.Join(" ", sec.ToArray()));
				lines.Add("");
				lines.Add("2105 (signed mirror): " + ((z2105 != null) ? (z2105.Length + " hex") : "-"));
				this.ShowReport(fi ? "Suojaus / j\u00e4ljitett\u00e4vyys" : "Secured / traceability", lines, this.curMod.Id + "_secured.txt");
			}
			catch (Exception ex) { this.L(this.Er + " secured: " + ex.Message); }
		}

		// Offline search of zone/field names across every ECU in the loaded map.
		private void SearchAllEcus()
		{
			bool fi = this.lang == "fi";
			string q = this.PromptText(fi ? "Hae zoneja/kentti\u00e4 kaikista ECU:ista:" : "Search zones/fields across all ECUs:", "");
			if (string.IsNullOrEmpty(q)) { return; }
			q = q.Trim().ToLower();
			List<string> lines = new List<string>();
			int hits = 0;
			foreach (Module m in Data.Modules)
			{
				foreach (Zone z in m.Zones)
				{
					bool zoneHit = (z.Id ?? "").ToLower().Contains(q) || (z.Name ?? "").ToLower().Contains(q);
					List<string> fh = new List<string>();
					foreach (Field f in z.Fields) { if (f.L(this.lang).ToLower().Contains(q)) { fh.Add(f.L(this.lang)); } }
					if (zoneHit || fh.Count > 0) { hits++; lines.Add(m.Id + "  " + z.Id + "  " + z.Name); foreach (string s in fh) { lines.Add("      - " + s); } }
				}
			}
			if (lines.Count == 0) { lines.Add(fi ? "Ei osumia." : "No matches."); }
			else { lines.Insert(0, (fi ? "Osumia: " : "Matches: ") + hits); lines.Insert(1, ""); }
			this.ShowReport((fi ? "Haku kaikista ECU:ista: " : "Search across ECUs: ") + q, lines, "search.txt");
		}

		// Clone selected zones from a reference car dump (CSV) into the current ECU.
		// Shows a checklist with decoded old->new per differing zone; writes only the picked
		// ones, guarded + verified + logged. Secured zones are unchecked by default.
		private void CloneFromReference()
		{
			if (this.BlockedReadOnly()) { return; }
			if (this.NoUnlockKey()) { return; }
			bool fi = this.lang == "fi";
			if (!this.Need()) { return; }
			if (this.curMod == null || this.views == null || this.views.Count == 0) { MessageBox.Show(fi ? "Lue ensin nykyinen ECU." : "Read the current ECU first."); return; }
			string file;
			using (OpenFileDialog ofd = new OpenFileDialog())
			{
				string bdir = Path.Combine(Plat.DataDir, "backup");
				if (Directory.Exists(bdir)) { ofd.InitialDirectory = bdir; }
				ofd.Filter = "Backup CSV|*.csv|All files|*.*";
				if (ofd.ShowDialog(this) != DialogResult.OK) { return; }
				file = ofd.FileName;
			}
			string ecuId = null;
			Dictionary<string, string> refRows = new Dictionary<string, string>();
			try
			{
				foreach (string raw in File.ReadAllLines(file))
				{
					string line = raw.Trim(); if (line.Length == 0) { continue; }
					string[] a = line.Split(new char[] { ';' });
					if (a.Length >= 2 && (a[0].Equals("ECU", StringComparison.OrdinalIgnoreCase) || a[0].Equals("Module", StringComparison.OrdinalIgnoreCase))) { ecuId = a[1].Split(new char[] { ' ' })[0].Trim(); }
					else if (a.Length == 2 && Regex.IsMatch(a[0].Trim(), "^[0-9A-Fa-f]{3,4}$") && Regex.IsMatch(a[1].Trim(), "^[0-9A-Fa-f]+$")) { refRows[a[0].Trim().ToUpper()] = a[1].Trim().ToUpper(); }
				}
			}
			catch (Exception ex) { MessageBox.Show("CSV: " + ex.Message); return; }
			if (this.KwpBackup(ecuId)) { return; }
			if (ecuId == null || refRows.Count == 0) { MessageBox.Show(fi ? "Backup-tiedostoa ei tunnistettu." : "Not a recognised backup file."); return; }
			if (!ecuId.Equals(this.curMod.Id, StringComparison.OrdinalIgnoreCase))
			{
				if (MessageBox.Show((fi ? "Viitedumppi on ECU:lle " : "Reference dump is for ECU ") + ecuId + (fi ? ", nykyinen on " : ", current is ") + this.curMod.Id + (fi ? ". Jatketaanko silti?" : ". Continue anyway?"), fi ? "Eri ECU" : "Different ECU", MessageBoxButtons.YesNo, MessageBoxIcon.Warning) != DialogResult.Yes) { return; }
			}
			List<ZoneView> cand = new List<ZoneView>();
			List<string> refVals = new List<string>();
			List<string> labels = new List<string>();
			List<bool> secFlags = new List<bool>();
			foreach (ZoneView v in this.views)
			{
				if (v.Zone == null) { continue; }
				string id = v.Zone.Id.ToUpper();
				string rv;
				if (!refRows.TryGetValue(id, out rv)) { continue; }
				if (rv.Equals(v.OrigHex, StringComparison.OrdinalIgnoreCase)) { continue; }
				if (rv.Length != v.OrigHex.Length) { continue; }
				bool sec = this.securedMod == this.curMod && this.securedIds != null && this.securedIds.Contains(id);
				string diff = "";
				try { List<string> dd = this.DecodeZoneDiff(v, Hex.ToBytes(rv)); if (dd.Count > 0) { diff = string.Join("; ", dd.ToArray()); } } catch { }
				cand.Add(v); refVals.Add(rv); secFlags.Add(sec);
				labels.Add((sec ? "[SEC] " : "") + id + "  " + v.OrigHex + " -> " + rv + (diff.Length > 0 ? ("   (" + diff + ")") : ""));
			}
			if (cand.Count == 0) { MessageBox.Show(fi ? "Ei eroja viitedumppiin (tai eri koko)." : "No differences vs the reference (or size mismatch)."); return; }
			List<int> chosen = this.PickFromChecklist(fi ? "Valitse kloonattavat zonet referenssist\u00e4" : "Select zones to clone from the reference", labels, secFlags);
			if (chosen == null || chosen.Count == 0) { return; }
			List<KeyValuePair<string, string>> writes = new List<KeyValuePair<string, string>>();
			bool anySec = false;
			foreach (int i in chosen) { writes.Add(new KeyValuePair<string, string>(cand[i].Zone.Id, refVals[i])); if (secFlags[i]) { anySec = true; } }
			if (anySec && MessageBox.Show(fi ? "Valinnassa on SUOJATTUJA zoneja (2104). Jatketaanko?" : "Selection includes SECURED zones (2104). Continue?", fi ? "Suojatut zonet" : "Secured zones", MessageBoxButtons.YesNo, MessageBoxIcon.Warning) != DialogResult.Yes) { return; }
			try { string bpath = this.SaveBackup(); this.L((fi ? "Varmuuskopio: " : "Backup: ") + bpath); }
			catch (Exception ex) { MessageBox.Show((fi ? "Varmuuskopio ep\u00e4onnistui: " : "Backup failed: ") + ex.Message + (fi ? "\nKloonaus peruttu." : "\nClone aborted.")); return; }
			try
			{
				if (!this.OpenSession()) { return; }
				bool kwpSec = this.curMod.Zones.Count > 0 && this.curMod.Zones[0].Id.Length == 2;
				string seed = this.Tx(kwpSec ? "2783" : "2703", 800);
				int si = seed.IndexOf(kwpSec ? "6783" : "6703");
				if (si < 0) { this.Tx(Module.IsKwp2004(this.curMod.Id) ? "1081" : "1001", 300); this.L(this.Er + ": no seed."); return; }
				string key = Sk.Key(this.curMod.Key, Hex.ToBytes(seed.Substring(si + 4, 8)));
				if (!this.Tx((kwpSec ? "2784" : "2704") + key, 800).Contains(kwpSec ? "6784" : "6704")) { this.Tx(Module.IsKwp2004(this.curMod.Id) ? "1081" : "1001", 300); this.L(this.Er + ": unlock rejected."); return; }
				int ok = 0;
				foreach (KeyValuePair<string, string> w in writes)
				{
					string id = w.Key;
					ZoneView lv = this.views.FirstOrDefault((ZoneView z) => z.Zone.Id.Equals(id, StringComparison.OrdinalIgnoreCase));
					string live = this.ReadZone(id, 800);
					if (live == null || (lv != null && !live.Equals(lv.OrigHex, StringComparison.OrdinalIgnoreCase))) { this.L("GUARD " + id + (fi ? " muuttunut - ohitettu." : " changed since it was read - skipped.")); this.AppendChangeLog(this.curMod, id, (lv != null ? lv.OrigHex : ""), w.Value, "CLONE-GUARD-SKIP:" + live); continue; }
					if (!this.Tx((id.Length == 2 ? "3B" : "2E") + id + w.Value, 2000).Contains((id.Length == 2 ? "7B" : "6E") + id)) { this.L(this.Er + " " + id + ": write rejected."); this.AppendChangeLog(this.curMod, id, live, w.Value, "CLONE-REJECTED"); continue; }
					string vr = this.ReadZone(id, 800);
					if (vr != null && vr.Equals(w.Value, StringComparison.OrdinalIgnoreCase)) { ok++; if (lv != null) { FieldEdits.Accept(lv, vr); } this.L("CLONE OK " + id + " -> " + w.Value); this.AppendChangeLog(this.curMod, id, live, w.Value, "CLONE-OK"); if (this.curMod.Trace == "yes" || this.curMod.Trace == "try") { this.Tx("2E2901FD000000010101", 2000); } }
					else { this.L(this.Check + id + ": " + vr); this.AppendChangeLog(this.curMod, id, live, w.Value, "CLONE-VERIFY-FAIL:" + vr); }
				}
				this.Tx(Module.IsKwp2004(this.curMod.Id) ? "1081" : "1001", 300);
				this.Render();
				MessageBox.Show((fi ? "Kloonattu " : "Cloned ") + ok + "/" + writes.Count + (fi ? " zonea." : " zones."));
			}
			catch (Exception ex) { try { this.Tx(Module.IsKwp2004(this.curMod.Id) ? "1081" : "1001", 300); } catch { } this.L(this.Er + " clone: " + ex.Message); this.Render(); }
		}

		// Backups of 2004-era modules mix settings with live and identification records, and nothing in
		// the file says which may be written back. Say so instead of "not a recognised backup file".
		private bool KwpBackup(string ecuId)
		{
			if (ecuId == null || !Module.IsKwp2004(ecuId)) { return false; }
			MessageBox.Show((this.lang == "fi") ? "2004-sukupolven (KWP2000) moduulin varmuuskopiota ei voi viel\u00e4 palauttaa automaattisesti. Sen voi avata ja vertailla." : "Backups of 2004-generation (KWP2000) modules can't be written back automatically yet. You can still view and compare them.", "KWP2000", MessageBoxButtons.OK, MessageBoxIcon.Information);
			return true;
		}

		// Generic checklist picker. Returns chosen 0-based indices, or null if cancelled.
		private List<int> PickFromChecklist(string title, List<string> items, List<bool> secFlags)
		{
			List<int> result = null;
			bool fi = this.lang == "fi";
			Form f = new Form { Text = title, Width = 860, Height = 560, StartPosition = FormStartPosition.CenterParent, Font = this.Font, BackColor = Theme.Bg, ForeColor = Theme.Text };
			CheckedListBox clb = new CheckedListBox { Dock = DockStyle.Fill, Font = Theme.Mono(9f), BackColor = Theme.Panel, ForeColor = Theme.Text, BorderStyle = BorderStyle.None, CheckOnClick = true, HorizontalScrollbar = true };
			for (int i = 0; i < items.Count; i++) { clb.Items.Add(items[i], !(secFlags != null && i < secFlags.Count && secFlags[i])); }
			Panel bar = new Panel { Dock = DockStyle.Bottom, Height = 46, BackColor = Theme.Bg };
			Button ball = new Button { Left = 8, Top = 9, Width = 120, Height = 28, Text = fi ? "Valitse kaikki" : "Select all" };
			Button bnone = new Button { Left = 134, Top = 9, Width = 120, Height = 28, Text = fi ? "Tyhjenn\u00e4" : "Clear" };
			Button bok = new Button { Left = 600, Top = 9, Width = 110, Height = 28, Text = "OK", DialogResult = DialogResult.OK };
			Button bcancel = new Button { Left = 716, Top = 9, Width = 110, Height = 28, Text = fi ? "Peruuta" : "Cancel", DialogResult = DialogResult.Cancel };
			Theme.Btn(ball, Theme.Card, Theme.Text); Theme.Btn(bnone, Theme.Card, Theme.Text); Theme.Btn(bok, Theme.Green, Color.White); Theme.Btn(bcancel, Theme.Card, Theme.Text);
			ball.Click += delegate(object s2, EventArgs e2) { for (int i = 0; i < clb.Items.Count; i++) { clb.SetItemChecked(i, true); } };
			bnone.Click += delegate(object s2, EventArgs e2) { for (int i = 0; i < clb.Items.Count; i++) { clb.SetItemChecked(i, false); } };
			bar.Controls.Add(ball); bar.Controls.Add(bnone); bar.Controls.Add(bok); bar.Controls.Add(bcancel);
			f.Controls.Add(clb); f.Controls.Add(bar); f.AcceptButton = bok; f.CancelButton = bcancel;
			if (f.ShowDialog(this) == DialogResult.OK) { result = new List<int>(); foreach (int idx in clb.CheckedIndices) { result.Add(idx); } }
			f.Dispose();
			return result;
		}

		// Token: 0x06000093 RID: 147 RVA: 0x0000B620 File Offset: 0x00009820
		private void RestoreBackup()
		{
			if (this.BlockedReadOnly()) { return; }
			if (!this.busy)
			{
				if (this.trans == null || !this.trans.IsOpen)
				{
					MessageBox.Show((this.lang == "fi") ? "Ei yhteytt\u00e4." : "Not connected.");
				}
				else
				{
					string fileName;
					using (OpenFileDialog openFileDialog = new OpenFileDialog())
					{
						string text = Path.Combine(Plat.DataDir, "backup");
						if (Directory.Exists(text))
						{
							openFileDialog.InitialDirectory = text;
						}
						openFileDialog.Filter = "Backup CSV|*.csv|All files|*.*";
						if (openFileDialog.ShowDialog(this) != DialogResult.OK)
						{
							return;
						}
						fileName = openFileDialog.FileName;
					}
					string ecuId = null;
					string backupVin = "";
					List<KeyValuePair<string, string>> rows = new List<KeyValuePair<string, string>>();
					try
					{
						foreach (string text2 in File.ReadAllLines(fileName))
						{
							string text3 = text2.Trim();
							if (text3.Length != 0)
							{
								string[] array2 = text3.Split(new char[]
								{
									';'
								});
								if (array2.Length >= 2 && (array2[0].Equals("ECU", StringComparison.OrdinalIgnoreCase) || array2[0].Equals("Module", StringComparison.OrdinalIgnoreCase)))
								{
									ecuId = array2[1].Split(new char[]
									{
										' '
									})[0].Trim();
								}
								else if (array2.Length >= 2 && array2[0].Equals("VIN", StringComparison.OrdinalIgnoreCase))
								{
									backupVin = array2[1].Trim();
								}
								else if (array2.Length == 2 && Regex.IsMatch(array2[0].Trim(), "^[0-9A-Fa-f]{3,4}$") && Regex.IsMatch(array2[1].Trim(), "^[0-9A-Fa-f]+$"))
								{
									rows.Add(new KeyValuePair<string, string>(array2[0].Trim().ToUpper(), array2[1].Trim().ToUpper()));
								}
							}
						}
					}
					catch (Exception ex)
					{
						MessageBox.Show("CSV: " + ex.Message);
						return;
					}
					if (this.KwpBackup(ecuId))
					{
						return;
					}
					// A backup from another car: ask before going on.
					if (this.IsValidVin(backupVin) && this.IsValidVin(this.vin) && !backupVin.Equals(this.vin, StringComparison.OrdinalIgnoreCase)
						&& MessageBox.Show((this.lang == "fi") ? ("Varmuuskopio on toisesta autosta.\n\nVarmuuskopion VIN: " + backupVin + "\nAuton VIN: " + this.vin + "\n\nJatketaanko?") : ("This backup is from another car.\n\nBackup VIN: " + backupVin + "\nCar VIN: " + this.vin + "\n\nContinue anyway?"), "VIN", MessageBoxButtons.YesNo, MessageBoxIcon.Warning, MessageBoxDefaultButton.Button2) != DialogResult.Yes)
					{
						return;
					}
					if (ecuId == null || rows.Count == 0)
					{
						MessageBox.Show((this.lang == "fi") ? "Backup-tiedostoa ei tunnistettu." : "Not a recognised backup file.");
					}
					else
					{
						Module mod = Data.Modules.FirstOrDefault((Module m) => m.Id.Equals(ecuId, StringComparison.OrdinalIgnoreCase));
						if (mod == null)
						{
							MessageBox.Show(((this.lang == "fi") ? "Tuntematon ECU: " : "Unknown ECU: ") + ecuId);
						}
						else
						{
							int num = this.shown.IndexOf(mod);
							if (num < 0)
							{
								this.PopulateModules(Data.Modules);
								num = this.shown.IndexOf(mod);
							}
							if (num >= 0)
							{
								this.cbModule.SelectedIndex = num;
							}
							this.curMod = mod;
							this.busy = true;
							this.SetButtons(false);
							new Thread(delegate()
							{
								int num2 = 0;
								int total = 0;
								try
								{
									this.trans.SelectEcu(mod.Tx, mod.Rx);
									if (!this.Tx(Module.OpenCmd(mod.Id), 1200).Contains(Module.OpenOk(mod.Id)))
									{
										this.L(this.Er + " 1003.");
									}
									else
									{
										List<KeyValuePair<string, string>> list = new List<KeyValuePair<string, string>>();
										List<KeyValuePair<string, string>> list2 = new List<KeyValuePair<string, string>>();
										int num3 = 0;
										foreach (KeyValuePair<string, string> item in rows)
										{
											num3++;
											this.Status(string.Concat(new object[]
											{
												(this.lang == "fi") ? "Luetaan " : "Reading ",
												num3,
												"/",
												rows.Count,
												"  ",
												item.Key
											}));
											string text4 = this.ReadZone(item.Key, 800);
											if (text4 != null)
											{
												list.Add(new KeyValuePair<string, string>(item.Key, text4));
												if (!text4.Equals(item.Value, StringComparison.OrdinalIgnoreCase))
												{
													list2.Add(item);
												}
											}
										}
										try
										{
											string str = this.SaveBackupRows(mod, list);
											this.L(((this.lang == "fi") ? "Turvakopio nyky-tilasta: " : "Safety backup of current state: ") + str);
										}
										catch (Exception be)
										{
											// Same rule as a normal write: no backup, no write.
											this.Tx(Module.CloseCmd(mod.Id), 300);
											this.L(this.Er + " backup, restore aborted: " + be.Message);
											return;
										}
										if (list2.Count == 0)
										{
											this.Tx((this.curMod != null && (Module.IsKwp2004(this.curMod.Id))) ? "1081" : "1001", 300);
											this.BeginInvoke(new Action(delegate()
											{
												MessageBox.Show((this.lang == "fi") ? "Kaikki zonet jo backupin mukaiset." : "All zones already match the backup.");
											}));
										}
										else
										{
											total = list2.Count;
											bool proceed = false;
											StringBuilder prev = new StringBuilder();
											if (!mod.Verified)
											{
												prev.AppendLine((this.lang == "fi") ? "! ECU:n avainta ei varmistettu - kirjoitus voi ep\u00e4onnistua.\n" : "! ECU key not car-verified - write may fail.\n");
											}
											foreach (KeyValuePair<string, string> keyValuePair in list2)
											{
												string text5 = "";
												foreach (KeyValuePair<string, string> keyValuePair2 in list)
												{
													if (keyValuePair2.Key == keyValuePair.Key)
													{
														text5 = keyValuePair2.Value;
														break;
													}
												}
												prev.AppendLine(string.Concat(new string[]
												{
													keyValuePair.Key,
													":  ",
													text5,
													"  ->  ",
													keyValuePair.Value
												}));
											}
											this.Invoke(new Action(delegate()
											{
												proceed = (MessageBox.Show(((this.lang == "fi") ? string.Concat(new object[]
												{
													"Palautetaanko ",
													total,
													" zonea ECU:hun ",
													mod.Id,
													"?\n\n"
												}) : string.Concat(new object[]
												{
													"Restore ",
													total,
													" zones to ",
													mod.Id,
													"?\n\n"
												})) + prev, (this.lang == "fi") ? "Palauta" : "Restore", MessageBoxButtons.YesNo, MessageBoxIcon.Exclamation) == DialogResult.Yes);
											}));
											if (!proceed)
											{
												this.Tx((this.curMod != null && (Module.IsKwp2004(this.curMod.Id))) ? "1081" : "1001", 300);
											}
											else
											{
												string text6 = this.Tx("2703", 800);
												int num4 = text6.IndexOf("6703");
												if (num4 < 0)
												{
													this.Tx((this.curMod != null && (Module.IsKwp2004(this.curMod.Id))) ? "1081" : "1001", 300);
													this.L(this.Er + ": no seed.");
												}
												else
												{
													byte[] chg = Hex.ToBytes(text6.Substring(num4 + 4, 8));
													string str2 = Sk.Key(mod.Key, chg);
													if (!this.Tx("2704" + str2, 800).Contains("6704"))
													{
														this.Tx((this.curMod != null && (Module.IsKwp2004(this.curMod.Id))) ? "1081" : "1001", 300);
														this.L(this.Er + ": unlock rejected (wrong/unknown key?).");
													}
													else
													{
														foreach (KeyValuePair<string, string> keyValuePair in list2)
														{
															if (!this.Tx((((keyValuePair.Key).Length == 2) ? "3B" : "2E") + keyValuePair.Key + keyValuePair.Value, 2000).Contains((((keyValuePair.Key).Length == 2) ? "7B" : "6E") + keyValuePair.Key))
															{
																this.L(this.Er + " " + keyValuePair.Key + ": write rejected.");
															}
															else
															{
																string text7 = this.ReadZone(keyValuePair.Key, 800);
																if (text7 != null && text7.Equals(keyValuePair.Value, StringComparison.OrdinalIgnoreCase))
																{
																	num2++;
																	this.L("OK " + keyValuePair.Key + " -> " + keyValuePair.Value);
																}
																else
																{
																	this.L(this.Check + keyValuePair.Key + ": " + text7);
																}
																if (mod.Trace == "yes" || mod.Trace == "try")
																{
																	if (this.Tx("2E2901FD000000010101", 2000).Contains("6E2901"))
																	{
																		this.L("2901 " + keyValuePair.Key + " OK.");
																	}
																}
															}
														}
														this.Tx((this.curMod != null && (Module.IsKwp2004(this.curMod.Id))) ? "1081" : "1001", 300);
													}
												}
											}
										}
									}
								}
								catch (Exception ex2)
								{
									try
									{
										this.Tx((this.curMod != null && (Module.IsKwp2004(this.curMod.Id))) ? "1081" : "1001", 300);
									}
									catch
									{
									}
									this.L(this.Er + " restore: " + ex2.Message);
								}
								finally
								{
									int okF = num2;
									int totF = total;
									this.BeginInvoke(new Action(delegate()
									{
										this.busy = false;
										this.SetButtons(true);
										this.lblStatus.Text = ((this.trans != null && this.trans.IsOpen) ? (this.T("connto") + this.ConnTarget()) : this.T("noconn"));
										this.lblStatus.ForeColor = ((this.trans != null && this.trans.IsOpen) ? Theme.Green : Theme.Red);
										this.views = new List<ZoneView>();
										this.Render();
										this.btnWrite.Enabled = false;
										if (totF > 0)
										{
											MessageBox.Show(string.Concat(new object[]
											{
												(this.lang == "fi") ? "Palautettu " : "Restored ",
												okF,
												"/",
												totF,
												(this.lang == "fi") ? " zonea." : " zones."
											}));
										}
									}));
								}
							})
							{
								IsBackground = true
							}.Start();
						}
					}
				}
			}
		}

		// Token: 0x06000098 RID: 152 RVA: 0x0000C178 File Offset: 0x0000A378
		private void ViewBackup()
{
    string fileName;
    using (OpenFileDialog ofd = new OpenFileDialog())
    {
        string bdir = Path.Combine(Plat.DataDir, "backup");
        if (Directory.Exists(bdir)) { ofd.InitialDirectory = bdir; }
        ofd.Filter = "Backup CSV|*.csv|All files|*.*";
        if (ofd.ShowDialog(this) != DialogResult.OK) { return; }
        fileName = ofd.FileName;
    }
    string ecuId = null; string vin = ""; string ts = "";
    List<KeyValuePair<string, string>> rows = new List<KeyValuePair<string, string>>();
    try
    {
        foreach (string ln in File.ReadAllLines(fileName))
        {
            string t = ln.Trim();
            if (t.Length == 0) { continue; }
            string[] a = t.Split(new char[] { ';' });
            if (a.Length >= 2 && (a[0].Equals("ECU", StringComparison.OrdinalIgnoreCase) || a[0].Equals("Module", StringComparison.OrdinalIgnoreCase))) { ecuId = a[1].Split(new char[] { ' ' })[0].Trim(); }
            else if (a.Length >= 2 && a[0].Equals("VIN", StringComparison.OrdinalIgnoreCase)) { vin = a[1].Trim(); }
            else if (a.Length >= 2 && a[0].Equals("Timestamp", StringComparison.OrdinalIgnoreCase)) { ts = a[1].Trim(); }
            else if (a.Length == 2 && Regex.IsMatch(a[0].Trim(), "^[0-9A-Fa-f]{2,4}$") && Regex.IsMatch(a[1].Trim(), "^[0-9A-Fa-f]+$")) { rows.Add(new KeyValuePair<string, string>(a[0].Trim().ToUpper(), a[1].Trim().ToUpper())); }
        }
    }
    catch (Exception ex) { MessageBox.Show("CSV: " + ex.Message); return; }
    if (ecuId == null || rows.Count == 0) { MessageBox.Show((this.lang == "fi") ? "Backup-tiedostoa ei tunnistettu." : "Not a recognised backup file."); return; }
    Module mod = Data.Modules.FirstOrDefault((Module m) => m.Id.Equals(ecuId, StringComparison.OrdinalIgnoreCase));
    // Module variants differ: use the layout of the part number in the file.
    if (mod != null && mod.Car != null)
    {
        string partNote;
        EcuSession.FitFile(mod, rows, out partNote);
    }
    bool fi = this.lang == "fi";
    int off = (mod != null) ? mod.ByteOffset : 0;
    List<string> lines = new List<string>();
    lines.Add("ECU: " + ecuId + ((mod != null) ? ("  (" + mod.Name + ")") : (fi ? "  (tuntematon)" : "  (unknown)")));
    if (vin != "") { lines.Add("VIN: " + vin); }
    if (ts != "") { lines.Add((fi ? "Aika: " : "Time: ") + ts); }
    lines.Add("");
    foreach (KeyValuePair<string, string> row in rows)
    {
        string zid = row.Key;
        byte[] bytes = Hex.ToBytes(row.Value);
        Zone zone = (mod != null) ? mod.Zones.FirstOrDefault((Zone z) => z.Id.Equals(zid, StringComparison.OrdinalIgnoreCase)) : null;
        List<Field> flds = new List<Field>();
        if (zone != null) { foreach (Field f in zone.Fields) { if (f.Shows(bytes, off)) { flds.Add(f); } } }
        if (flds.Count > 0)
        {
            lines.Add(zid + "  " + zone.Name);
            foreach (Field f in flds)
            {
                if (f.Car != null) { lines.Add("    " + f.L(this.lang) + ": " + f.Car.Text(f.Car.Cut(bytes, null))); continue; }
                int mask = Convert.ToInt32(f.Mask, 16);
                int val = (int)bytes[f.ByteStart + off] & mask;
                string disp = "0x" + val.ToString("X2");
                foreach (Opt o in f.Options) { if ((Convert.ToInt32(o.Val, 16) & mask) == val) { disp = o.L(this.lang); break; } }
                lines.Add("    " + f.L(this.lang) + ": " + disp);
            }
        }
        else { lines.Add(zid + ((zone != null) ? ("  " + zone.Name) : (fi ? "  (tuntematon zone)" : "  (unknown zone)")) + "   [raw " + row.Value + "]"); }
    }
    Form form = new Form { Text = (fi ? "Varmuuskopion tarkastelu - " : "Backup viewer - ") + Path.GetFileName(fileName), Width = 740, Height = 580, StartPosition = FormStartPosition.CenterParent, Font = this.Font, BackColor = Theme.Bg, ForeColor = Theme.Text };
    ListBox lb = new ListBox { Dock = DockStyle.Fill, Font = Theme.Mono(9.5f), BackColor = Theme.Panel, ForeColor = Theme.Text, BorderStyle = BorderStyle.None, HorizontalScrollbar = true };
    foreach (string s in lines) { lb.Items.Add(s); }
    Panel bar = new Panel { Dock = DockStyle.Bottom, Height = 46, BackColor = Theme.Bg };
    Button save = new Button { Left = 8, Top = 9, Width = 220, Height = 28, Text = (fi ? "Tallenna .txt" : "Save .txt") };
    Theme.Btn(save, Theme.Card, Theme.Text);
    save.Click += delegate(object s2, EventArgs e2)
    {
        using (SaveFileDialog sfd = new SaveFileDialog())
        {
            sfd.Filter = "Text|*.txt";
            sfd.FileName = ecuId + "_" + ((vin != "") ? vin : "config") + ".txt";
            if (sfd.ShowDialog(form) == DialogResult.OK) { try { File.WriteAllText(sfd.FileName, string.Join("\r\n", lines.ToArray()), new UTF8Encoding(false)); } catch (Exception ex2) { MessageBox.Show(ex2.Message); } }
        }
    };
    bar.Controls.Add(save);
    form.Controls.Add(lb);
    form.Controls.Add(bar);
    form.ShowDialog(this);
}
		private Dictionary<string, string> ParseBackup(string file, out string ecuId)
		{
			ecuId = null;
			Dictionary<string, string> d = new Dictionary<string, string>();
			foreach (string ln in File.ReadAllLines(file))
			{
				string t = ln.Trim();
				if (t.Length == 0) { continue; }
				string[] a = t.Split(new char[] { ';' });
				if (a.Length >= 2 && (a[0].Equals("ECU", StringComparison.OrdinalIgnoreCase) || a[0].Equals("Module", StringComparison.OrdinalIgnoreCase))) { ecuId = a[1].Split(new char[] { ' ' })[0].Trim(); }
				else if (a.Length == 2 && Regex.IsMatch(a[0].Trim(), "^[0-9A-Fa-f]{2,4}$") && Regex.IsMatch(a[1].Trim(), "^[0-9A-Fa-f]+$")) { d[a[0].Trim().ToUpper()] = a[1].Trim().ToUpper(); }
			}
			return d;
		}

		private string DecodeField(Module mod, Field f, byte[] bytes)
		{
			int off = (mod != null) ? mod.ByteOffset : 0;
			if (!f.Shows(bytes, off)) { return null; }
			if (f.Car != null) { return f.Car.Text(f.Car.Cut(bytes, null)); }
			int mask = Convert.ToInt32(f.Mask, 16);
			int val = (int)bytes[f.ByteStart + off] & mask;
			foreach (Opt o in f.Options) { if ((Convert.ToInt32(o.Val, 16) & mask) == val) { return o.L(this.lang); } }
			return "0x" + val.ToString("X2");
		}

		private void ShowReport(string title, List<string> lines, string saveName)
		{
			bool fi = this.lang == "fi";
			Form form = new Form { Text = title, Width = 760, Height = 600, StartPosition = FormStartPosition.CenterParent, Font = this.Font, BackColor = Theme.Bg, ForeColor = Theme.Text };
			ListBox lb = new ListBox { Dock = DockStyle.Fill, Font = Theme.Mono(9.5f), BackColor = Theme.Panel, ForeColor = Theme.Text, BorderStyle = BorderStyle.None, HorizontalScrollbar = true };
			foreach (string s in lines) { lb.Items.Add(s); }
			Panel bar = new Panel { Dock = DockStyle.Bottom, Height = 46, BackColor = Theme.Bg };
			Button save = new Button { Left = 8, Top = 9, Width = 220, Height = 28, Text = (fi ? "Tallenna .txt" : "Save .txt") };
			Theme.Btn(save, Theme.Card, Theme.Text);
			save.Click += delegate(object s2, EventArgs e2)
			{
				using (SaveFileDialog sfd = new SaveFileDialog())
				{
					sfd.Filter = "Text|*.txt"; sfd.FileName = saveName;
					if (sfd.ShowDialog(form) == DialogResult.OK) { try { File.WriteAllText(sfd.FileName, string.Join("\r\n", lines.ToArray()), new UTF8Encoding(false)); } catch (Exception ex) { MessageBox.Show(ex.Message); } }
				}
			};
			bar.Controls.Add(save); form.Controls.Add(lb); form.Controls.Add(bar); form.ShowDialog(this);
		}

		private void ExportConfig()
		{
			bool fi = this.lang == "fi";
			if (this.views == null || this.views.Count == 0) { MessageBox.Show(fi ? "Lue ensin." : "Read first."); return; }
			int off = (this.curMod != null) ? this.curMod.ByteOffset : 0;
			List<string> lines = new List<string>();
			lines.Add("ECU: " + ((this.curMod != null) ? (this.curMod.Id + "  (" + this.curMod.Name + ")") : ""));
			if (!string.IsNullOrEmpty(this.vin)) { lines.Add("VIN: " + this.vin); }
			lines.Add((fi ? "Aika: " : "Time: ") + DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss"));
			lines.Add("");
			foreach (ZoneView v in this.views)
			{
				List<Field> flds = new List<Field>();
				foreach (Field f in v.Zone.Fields) { if (f.Shows(v.Bytes, off)) { flds.Add(f); } }
				if (flds.Count > 0)
				{
					lines.Add(v.Zone.Id + "  " + v.Zone.Name);
					foreach (Field f in flds) { lines.Add("    " + f.L(this.lang) + ": " + this.DecodeField(this.curMod, f, v.Bytes)); }
				}
				else { lines.Add(v.Zone.Id + "  " + v.Zone.Name + "   [raw " + v.OrigHex + "]"); }
			}
			this.ShowReport((fi ? "Luettu konfiguraatio" : "Read configuration"), lines, ((this.curMod != null) ? this.curMod.Id : "config") + "_" + (string.IsNullOrEmpty(this.vin) ? "config" : this.vin) + ".txt");
		}

		private void CompareBackups()
		{
			bool fi = this.lang == "fi";
			string fa; string fb;
			using (OpenFileDialog o1 = new OpenFileDialog())
			{
				string bdir = Path.Combine(Plat.DataDir, "backup"); if (Directory.Exists(bdir)) { o1.InitialDirectory = bdir; }
				o1.Title = fi ? "Valitse 1. varmuuskopio (vanha)" : "Select 1st backup (old)"; o1.Filter = "Backup CSV|*.csv|All files|*.*";
				if (o1.ShowDialog(this) != DialogResult.OK) { return; }
				fa = o1.FileName;
			}
			using (OpenFileDialog o2 = new OpenFileDialog())
			{
				o2.InitialDirectory = Path.GetDirectoryName(fa); o2.Title = fi ? "Valitse 2. varmuuskopio (uusi)" : "Select 2nd backup (new)"; o2.Filter = "Backup CSV|*.csv|All files|*.*";
				if (o2.ShowDialog(this) != DialogResult.OK) { return; }
				fb = o2.FileName;
			}
			string ia; string ib;
			Dictionary<string, string> da; Dictionary<string, string> db;
			try { da = this.ParseBackup(fa, out ia); db = this.ParseBackup(fb, out ib); }
			catch (Exception ex) { MessageBox.Show("CSV: " + ex.Message); return; }
			Module mod = Data.Modules.FirstOrDefault((Module m) => m.Id.Equals(ia, StringComparison.OrdinalIgnoreCase));
			List<string> lines = new List<string>();
			lines.Add((fi ? "Vertailu" : "Compare") + ": " + Path.GetFileName(fa) + "  ->  " + Path.GetFileName(fb));
			lines.Add("ECU: " + ia + ((ib != ia) ? (" / " + ib) : "") + ((mod != null) ? ("  (" + mod.Name + ")") : ""));
			lines.Add("");
			SortedSet<string> zones = new SortedSet<string>();
			foreach (string k in da.Keys) { zones.Add(k); }
			foreach (string k in db.Keys) { zones.Add(k); }
			int diffs = 0;
			foreach (string z in zones)
			{
				string va = da.ContainsKey(z) ? da[z] : null;
				string vb = db.ContainsKey(z) ? db[z] : null;
				if (va == vb) { continue; }
				diffs++;
				Zone zdef = (mod != null) ? mod.Zones.FirstOrDefault((Zone zz) => zz.Id.Equals(z, StringComparison.OrdinalIgnoreCase)) : null;
				lines.Add(z + ((zdef != null) ? ("  " + zdef.Name) : "") + ":  " + (va ?? "-") + "  ->  " + (vb ?? "-"));
				if (zdef != null && va != null && vb != null)
				{
					byte[] ba = Hex.ToBytes(va); byte[] bb = Hex.ToBytes(vb);
					foreach (Field f in zdef.Fields)
					{
						string la = this.DecodeField(mod, f, ba); string lb2 = this.DecodeField(mod, f, bb);
						if (la != null && lb2 != null && la != lb2) { lines.Add("      " + f.L(this.lang) + ": " + la + "  ->  " + lb2); }
					}
				}
			}
			if (diffs == 0) { lines.Add(fi ? "Ei eroja." : "No differences."); }
			this.ShowReport((fi ? "Vertaa varmuuskopioita" : "Compare backups"), lines, "compare_" + ia + ".txt");
		}}
}
