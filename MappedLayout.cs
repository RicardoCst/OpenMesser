// Where the values sit in a BSI2004 record that has no fixed layout (B2-B9, BD, C0-CD).
// The BSI sends its own parameter table: 35 <root B0|C0|D0> 00 00 <page> 11 (17 bytes a page). Values are packed in table
// order, fewer than 8 bits from the lowest bit up, 8 bits or more from a new byte (PSA-RE BSI ecu.yml).
// GPL-3.0.
using System;
using System.Collections.Generic;

namespace ZoneTool
{
	internal class MappedLayout
	{
		internal class Item
		{
			public MappedParam Param;
			public int Byte;
			public int Mask;   // within the first byte; 0xFF for values of 8 bits or more
			public int Shift;
		}

		public readonly List<Item> Items = new List<Item>();
		private readonly Dictionary<int, Item> byIndex = new Dictionary<int, Item>();

		// Index whose length nobody knows: everything after it is left out. -1 = none.
		public int UnknownIndex = -1;

		// Bytes the record should have (only meaningful when UnknownIndex is -1).
		public int ByteCount;

		public static MappedLayout Build(List<MappedParam> defs, List<int> present)
		{
			Dictionary<int, MappedParam> known = new Dictionary<int, MappedParam>();
			foreach (MappedParam mp in defs) { known[mp.Index] = mp; }
			MappedLayout r = new MappedLayout();
			int at = 0, bit = 0;
			foreach (int idx in present)
			{
				MappedParam mp;
				if (!known.TryGetValue(idx, out mp)) { r.UnknownIndex = idx; break; }
				Item it = new Item { Param = mp };
				if (mp.Len >= 8)
				{
					if (bit != 0) { at++; bit = 0; }
					it.Byte = at;
					it.Mask = 0xFF;
					at += (mp.Len + 7) / 8;
				}
				else
				{
					if (bit + mp.Len > 8) { at++; bit = 0; }
					it.Byte = at;
					it.Shift = bit;
					it.Mask = ((1 << mp.Len) - 1) << bit;
					bit += mp.Len;
					if (bit >= 8) { at++; bit = 0; }
				}
				r.Items.Add(it);
				r.byIndex[idx] = it;
			}
			r.ByteCount = at + ((bit > 0) ? 1 : 0);
			return r;
		}

		public bool Has(int index) { return this.byIndex.ContainsKey(index); }

		public Item Find(int index)
		{
			Item it;
			return this.byIndex.TryGetValue(index, out it) ? it : null;
		}

		// null = not in this BSI's table, or the answer is too short.
		public int? Get(byte[] data, int index)
		{
			Item it;
			if (data == null || !this.byIndex.TryGetValue(index, out it)) { return null; }
			int n = (it.Param.Len >= 8) ? ((it.Param.Len + 7) / 8) : 1;
			if (it.Byte + n > data.Length) { return null; }
			if (n == 1) { return (data[it.Byte] & it.Mask) >> it.Shift; }
			int v = 0;
			for (int i = 0; i < n; i++) { v = (v << 8) | data[it.Byte + i]; }
			return v;
		}

		// One page: 75 <root> <80, or FF = last> 00 00 <page> <length> <data> <CRC, low byte first>. null when it isn't right.
		private static byte[] PageData(string resp, string root, int page, out bool last)
		{
			last = false;
			byte[] b;
			try { b = Hex.ToBytes(resp); } catch (FormatException) { return null; }
			if (b.Length < 9 || b[0] != 0x75 || b[1] != Convert.ToByte(root, 16) || b[5] != page || b.Length < 9 + b[6]) { return null; }
			byte[] data = new byte[b[6]];
			Array.Copy(b, 7, data, 0, data.Length);
			if (Crc(data) != (b[7 + data.Length] | (b[8 + data.Length] << 8))) { return null; }
			last = b[2] == 0xFF;
			return data;
		}

		// CRC-16/X-25, over the data only.
		public static int Crc(byte[] data)
		{
			int c = 0xFFFF;
			foreach (byte x in data)
			{
				c ^= x;
				for (int i = 0; i < 8; i++) { c = ((c & 1) != 0) ? (c >> 1) ^ 0x8408 : c >> 1; }
			}
			return c ^ 0xFFFF;
		}

		// What a BSI with this table (hex) answers to a page request; for the invented cars and the tests.
		public static string Answer(string cmd, string table)
		{
			int page = Convert.ToInt32(cmd.Substring(8, 2), 16), size = Convert.ToInt32(cmd.Substring(10, 2), 16) * 2, at = (page - 1) * size;
			if (page < 1 || at >= table.Length) { return "7F3531"; }
			string part = table.Substring(at, Math.Min(size, table.Length - at));
			int c = Crc(Hex.ToBytes(part));
			return "75" + cmd.Substring(2, 2) + ((at + size >= table.Length) ? "FF" : "80") + "0000" + page.ToString("X2") + (part.Length / 2).ToString("X2") + part + (c & 0xFF).ToString("X2") + (c >> 8).ToString("X2");
		}

		// The table under one root: record low nibble -> parameter indexes in packing order. Empty when refused or damaged.
		public static Dictionary<int, List<int>> ReadTable(Func<string, string> send, string root)
		{
			List<byte> payload = new List<byte>();
			bool last = false;
			for (int n = 1; n <= 60 && !last; n++)
			{
				byte[] data = null;
				// A damaged page would move every value after it: ask again once, then give up on the table.
				for (int t = 0; t < 2 && data == null; t++)
				{
					string resp = send("35" + root + "0000" + n.ToString("X2") + "11") ?? "";
					while (resp.StartsWith("7F3578")) { resp = resp.Substring(6); }   // "wait" answers
					if (resp.StartsWith("7F35")) { break; }
					data = PageData(resp, root, n, out last);
				}
				if (data == null) { return new Dictionary<int, List<int>>(); }
				payload.AddRange(data);
			}
			// Records: <nibble> <index...>, separated by FF.
			Dictionary<int, List<int>> res = new Dictionary<int, List<int>>();
			List<int> cur = null;
			foreach (byte b in payload)
			{
				if (b == 0xFF) { cur = null; continue; }
				if (cur == null) { res[b & 0x0F] = cur = new List<int>(); }
				else { cur.Add((int)b); }
			}
			return res;
		}
	}
}
