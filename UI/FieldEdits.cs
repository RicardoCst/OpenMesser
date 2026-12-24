// Stellantis Config Messer (GPL-3.0).
using System;
using System.Text.RegularExpressions;
using System.Windows.Forms;
namespace ZoneTool
{
	// Changes the user has made to a zone but not written yet. The field list is rebuilt when
	// searching, switching language, toggling "Decoded only" or collapsing a zone; the changes live
	// here (in ZoneView.Pending / PendingRaw) rather than only in the controls, so they survive that.
	internal static class FieldEdits
	{
		private static string State(Control c)
		{
			CheckBox ck = c as CheckBox;
			if (ck != null) { return ck.Checked ? "1" : "0"; }
			ComboBox cb = c as ComboBox;
			if (cb != null) { return cb.SelectedIndex.ToString(); }
			return c.Text.Trim();
		}

		// The state the control had when it was built from the value read from the car (its Tag).
		private static string Original(Control c)
		{
			if (c.Tag is bool) { return (bool)c.Tag ? "1" : "0"; }
			return (c.Tag == null) ? "" : c.Tag.ToString();
		}

		// Remember what the visible controls of a zone say. Controls put back to the original
		// value stop counting as a change.
		public static void Capture(ZoneView v)
		{
			for (int i = 0; i < v.Fs.Count && i < v.Cs.Count; i++)
			{
				string now = State(v.Cs[i]);
				if (now != Original(v.Cs[i])) { v.Pending[v.Fs[i]] = now; }
				else { v.Pending.Remove(v.Fs[i]); }
			}
			if (v.RawBox != null)
			{
				string raw = v.RawBox.Text.Trim().ToUpper().Replace(" ", "");
				v.PendingRaw = raw.Equals(v.OrigHex, StringComparison.OrdinalIgnoreCase) ? null : raw;
			}
		}

		// Put a remembered change back into a freshly built control. Its Tag keeps the original.
		public static void Show(ZoneView v, Field f, Control c)
		{
			string s;
			if (!v.Pending.TryGetValue(f, out s)) { return; }
			CheckBox ck = c as CheckBox;
			ComboBox cb = c as ComboBox;
			if (ck != null) { ck.Checked = (s == "1"); }
			else if (cb != null) { cb.SelectedIndex = int.Parse(s); }
			else { c.Text = s; }
		}

		// The zone's bytes with every pending change applied, whether or not its row is visible.
		// Bits nobody touched are kept exactly as read, also when their value isn't in the options.
		public static string BuildHex(ZoneView v, int byteOffset, string lang)
		{
			Capture(v);
			if (v.PendingRaw != null)
			{
				// Raw edits go to the ECU as typed: refuse anything that isn't whole hex bytes of the
				// zone's length instead of sending garbage.
				if (!Regex.IsMatch(v.PendingRaw, "^([0-9A-F]{2})*$"))
				{
					throw new FormatException(Txt.F("{0}: raw value must be hex bytes (0-9, A-F).", v.Zone.Id));
				}
				if (v.PendingRaw.Length != v.OrigHex.Length)
				{
					throw new FormatException(Txt.F("{0}: raw value must stay {1} bytes long (it is {2}).", v.Zone.Id, v.OrigHex.Length / 2, v.PendingRaw.Length / 2));
				}
				return v.PendingRaw;
			}
			if (v.Pending.Count == 0) { return v.OrigHex; }
			byte[] array = (byte[])v.Bytes.Clone();
			foreach (Field f in v.Zone.Fields)
			{
				string s;
				if (!v.Pending.TryGetValue(f, out s)) { continue; }
				int mask = Convert.ToInt32(f.Mask, 16);
				int bits;
				if (f.Type == "enum" && f.Options.Count >= 2)
				{
					bits = Convert.ToInt32(f.Options[int.Parse(s)].Val, 16) & mask;
				}
				else
				{
					try { bits = Convert.ToInt32(s, 16); }
					catch (Exception) { throw new FormatException(Txt.F("{0} {1}: '{2}' is not a hex number.", v.Zone.Id, f.L(lang), s)); }
					// The box shows the bits in place (masked). A value outside the mask is an error.
					if ((bits & ~mask) != 0)
					{
						throw new FormatException(Txt.F("{0} {1}: {2} doesn't fit mask {3}.", v.Zone.Id, f.L(lang), bits.ToString("X2"), mask.ToString("X2")));
					}
				}
				int at = f.ByteStart + byteOffset;
				if (at < array.Length) { array[at] = (byte)((array[at] & ~mask) | bits); }
			}
			return Hex.ToStr(array, array.Length);
		}

		// The car now holds this value: it becomes the zone's original and nothing is pending.
		// The caller redraws the list, since the visible controls still carry the old original.
		public static void Accept(ZoneView v, string hex)
		{
			v.OrigHex = hex;
			v.Bytes = Hex.ToBytes(hex);
			v.Pending.Clear();
			v.PendingRaw = null;
			v.Fs.Clear();
			v.Cs.Clear();
			v.RawBox = null;
		}
	}
}
