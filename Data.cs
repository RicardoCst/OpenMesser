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
	// Token: 0x02000006 RID: 6
	internal static class Data
	{
		// Token: 0x06000007 RID: 7 RVA: 0x0000210C File Offset: 0x0000030C
		private static string S(object o)
		{
			return (o == null) ? "" : o.ToString();
		}

		// Token: 0x06000008 RID: 8 RVA: 0x00002130 File Offset: 0x00000330
		private static Dictionary<string, object> D(object o)
		{
			return o as Dictionary<string, object>;
		}

		// Token: 0x06000009 RID: 9 RVA: 0x00002148 File Offset: 0x00000348
		private static object[] A(object o)
		{
			return o as object[];
		}

		// Token: 0x0600000A RID: 10 RVA: 0x00002160 File Offset: 0x00000360
		private static object[] Arr(object o)
		{
			object[] result;
			if (o == null)
			{
				result = new object[0];
			}
			else
			{
				object[] array = o as object[];
				if (array != null)
				{
					result = array;
				}
				else if (o is Dictionary<string, object>)
				{
					result = new object[]
					{
						o
					};
				}
				else
				{
					result = new object[0];
				}
			}
			return result;
		}

		// Token: 0x0600000B RID: 11 RVA: 0x000021C0 File Offset: 0x000003C0
		private static string Pick(Dictionary<string, object> d, params string[] keys)
		{
			foreach (string key in keys)
			{
				if (d.ContainsKey(key) && d[key] != null)
				{
					return Data.S(d[key]);
				}
			}
			return "";
		}

		// Token: 0x0600000C RID: 12 RVA: 0x00002250 File Offset: 0x00000450
		public static void Load(string path)
		{
			string input = File.ReadAllText(path, Encoding.UTF8);
			Dictionary<string, object> dictionary = Data.D(new JavaScriptSerializer
			{
				MaxJsonLength = 83886080
			}.DeserializeObject(input));
			if (dictionary.ContainsKey("seedkey"))
			{
				Dictionary<string, object> dictionary2 = Data.D(dictionary["seedkey"]);
				Data.Sec1 = (from x in Data.A(dictionary2["sec1"])
				select Convert.ToInt32(x)).ToArray<int>();
				Data.Sec2 = (from x in Data.A(dictionary2["sec2"])
				select Convert.ToInt32(x)).ToArray<int>();
			}
			Data.Modules.Clear();
			foreach (object o in Data.Arr(dictionary["modules"]))
			{
				Dictionary<string, object> dictionary3 = Data.D(o);
				if (dictionary3 != null)
				{
					Module module = new Module
					{
						Id = Data.S(dictionary3["id"]),
						Name = Data.S(dictionary3["name"]),
						Tx = Data.S(dictionary3["tx"]),
						Rx = Data.S(dictionary3["rx"]),
						Key = Data.S(dictionary3["key"]),
						Trace = (dictionary3.ContainsKey("traceability") ? Data.S(dictionary3["traceability"]) : "no"),
						ByteOffset = (dictionary3.ContainsKey("byteOffset") ? Convert.ToInt32(dictionary3["byteOffset"]) : 0),
						Verified = (dictionary3.ContainsKey("verified") && Convert.ToBoolean(dictionary3["verified"]))
					};
					if (dictionary3.ContainsKey("zones"))
					{
						foreach (object o2 in Data.Arr(dictionary3["zones"]))
						{
							Dictionary<string, object> dictionary4 = Data.D(o2);
							if (dictionary4 != null)
							{
								Zone zone = new Zone
								{
									Id = Data.S(dictionary4["id"]),
									Name = Data.Pick(dictionary4, new string[]
									{
										"name"
									})
								};
								if (dictionary4.ContainsKey("fields"))
								{
									foreach (object o3 in Data.Arr(dictionary4["fields"]))
									{
										Dictionary<string, object> dictionary5 = Data.D(o3);
										if (dictionary5 != null)
										{
											Field field = new Field
											{
												En = Data.Pick(dictionary5, new string[]
												{
													"en",
													"name"
												}),
												Fi = Data.Pick(dictionary5, new string[]
												{
													"fi"
												}),
												Desc = Data.Pick(dictionary5, new string[]
												{
													"desc"
												}),
												Type = Data.Pick(dictionary5, new string[]
												{
													"type"
												}),
												Mask = (dictionary5.ContainsKey("mask") ? Data.S(dictionary5["mask"]) : "FF"),
												ByteStart = (dictionary5.ContainsKey("byteStart") ? Convert.ToInt32(dictionary5["byteStart"]) : 0)
											};
											if (dictionary5.ContainsKey("options"))
											{
												foreach (object o4 in Data.Arr(dictionary5["options"]))
												{
													Dictionary<string, object> dictionary6 = Data.D(o4);
													if (dictionary6 != null)
													{
														field.Options.Add(new Opt
														{
															En = Data.Pick(dictionary6, new string[]
															{
																"en",
																"label"
															}),
															Fi = Data.Pick(dictionary6, new string[]
															{
																"fi"
															}),
															Val = Data.S(dictionary6["val"])
														});
													}
												}
											}
											zone.Fields.Add(field);
										}
									}
								}
								module.Zones.Add(zone);
							}
						}
					}
					Data.Modules.Add(module);
				}
			}
		}

		// Token: 0x0600000D RID: 13 RVA: 0x000027BC File Offset: 0x000009BC
		public static void LoadDtc(string path)
		{
			if (File.Exists(path))
			{
				Dictionary<string, object> dictionary = Data.D(new JavaScriptSerializer
				{
					MaxJsonLength = 83886080
				}.DeserializeObject(File.ReadAllText(path, Encoding.UTF8)));
				if (dictionary != null)
				{
					foreach (KeyValuePair<string, object> keyValuePair in dictionary)
					{
						Data.Dtc[keyValuePair.Key] = Data.S(keyValuePair.Value);
					}
				}
			}
		}

		// Token: 0x0600000E RID: 14 RVA: 0x00002870 File Offset: 0x00000A70
		public static void LoadOverlay(string path)
		{
			if (File.Exists(path))
			{
				try
				{
					Dictionary<string, object> dictionary = Data.D(new JavaScriptSerializer
					{
						MaxJsonLength = 83886080
					}.DeserializeObject(File.ReadAllText(path, Encoding.UTF8)));
					if (dictionary != null)
					{
						if (dictionary.ContainsKey("dtc"))
						{
							Dictionary<string, object> dictionary2 = Data.D(dictionary["dtc"]);
							if (dictionary2 != null)
							{
								foreach (KeyValuePair<string, object> keyValuePair in dictionary2)
								{
									Data.Dtc[keyValuePair.Key] = Data.S(keyValuePair.Value);
								}
							}
						}
						if (dictionary.ContainsKey("zones"))
						{
							Dictionary<string, object> dictionary3 = Data.D(dictionary["zones"]);
							if (dictionary3 != null)
							{
								foreach (KeyValuePair<string, object> keyValuePair in dictionary3)
								{
									Data.ZoneHints[keyValuePair.Key] = Data.S(keyValuePair.Value);
								}
							}
						}
					}
				}
				catch
				{
				}
			}
		}

		// Token: 0x04000017 RID: 23
		public static List<Module> Modules = new List<Module>();

		// Token: 0x04000018 RID: 24
		public static Dictionary<string, string> Dtc = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);

		// Token: 0x04000019 RID: 25
		public static Dictionary<string, string> ZoneHints = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);

		// CAN2004 classic-BSI telecoding, keyed by platform code (D2, B5, ...). Loaded on demand.
		public static Dictionary<string, List<Zone>> Can2004 = new Dictionary<string, List<Zone>>(StringComparer.OrdinalIgnoreCase);

		public static Dictionary<string, string> Can2004Car = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);

		// PSA-RE mapped-zone param definitions: zoneHex -> ordered list of params (index/len/type/label/values).
		// Positions are NOT fixed; the app computes them at runtime from the ECU's own 35-table (see PackMapped).
		public static Dictionary<string, List<MappedParam>> MappedParams = new Dictionary<string, List<MappedParam>>(StringComparer.OrdinalIgnoreCase);

		public static void LoadMappedParams(string path)
		{
			if (!File.Exists(path))
			{
				return;
			}
			try
			{
				Dictionary<string, object> root = Data.D(new JavaScriptSerializer { MaxJsonLength = 83886080 }.DeserializeObject(File.ReadAllText(path, Encoding.UTF8)));
				if (root == null || !root.ContainsKey("zones"))
				{
					return;
				}
				Dictionary<string, object> zs = Data.D(root["zones"]);
				if (zs == null)
				{
					return;
				}
				foreach (KeyValuePair<string, object> ze in zs)
				{
					List<MappedParam> list = new List<MappedParam>();
					foreach (object po in Data.Arr(ze.Value))
					{
						Dictionary<string, object> pd = Data.D(po);
						if (pd == null)
						{
							continue;
						}
						MappedParam mp = new MappedParam
						{
							Index = (pd.ContainsKey("index") ? Convert.ToInt32(pd["index"]) : 0),
							Len = (pd.ContainsKey("len") ? Convert.ToInt32(pd["len"]) : 1),
							Type = Data.Pick(pd, new string[] { "type" }),
							Label = Data.Pick(pd, new string[] { "label" })
						};
						if (pd.ContainsKey("values"))
						{
							foreach (object vo in Data.Arr(pd["values"]))
							{
								Dictionary<string, object> vd = Data.D(vo);
								if (vd != null)
								{
									mp.Values.Add(new Opt { Val = Data.Pick(vd, new string[] { "val" }), En = Data.Pick(vd, new string[] { "en" }), Fi = Data.Pick(vd, new string[] { "en" }) });
								}
							}
						}
						list.Add(mp);
					}
					list.Sort(delegate(MappedParam a, MappedParam b) { return a.Index.CompareTo(b.Index); });
					Data.MappedParams[ze.Key.ToUpper()] = list;
				}
			}
			catch
			{
			}
		}

		public static void LoadCan2004(string path)
		{
			if (!File.Exists(path))
			{
				return;
			}
			try
			{
				Dictionary<string, object> root = Data.D(new JavaScriptSerializer { MaxJsonLength = 83886080 }.DeserializeObject(File.ReadAllText(path, Encoding.UTF8)));
				if (root == null || !root.ContainsKey("platforms"))
				{
					return;
				}
				Dictionary<string, object> plats = Data.D(root["platforms"]);
				if (plats == null)
				{
					return;
				}
				foreach (KeyValuePair<string, object> pe in plats)
				{
					Dictionary<string, object> pd = Data.D(pe.Value);
					if (pd == null)
					{
						continue;
					}
					Data.Can2004Car[pe.Key] = (pd.ContainsKey("car") ? Data.S(pd["car"]) : pe.Key);
					List<Zone> zlist = new List<Zone>();
					if (pd.ContainsKey("zones"))
					{
						foreach (object zo in Data.Arr(pd["zones"]))
						{
							Dictionary<string, object> zd = Data.D(zo);
							if (zd == null)
							{
								continue;
							}
							Zone zone = new Zone { Id = Data.S(zd["id"]), Name = (zd.ContainsKey("name") ? Data.S(zd["name"]) : Data.S(zd["id"])) };
							if (zd.ContainsKey("fields"))
							{
								foreach (object fo in Data.Arr(zd["fields"]))
								{
									Dictionary<string, object> fd = Data.D(fo);
									if (fd == null)
									{
										continue;
									}
									Field field = new Field
									{
										En = Data.Pick(fd, new string[] { "en", "name" }),
										Fi = Data.Pick(fd, new string[] { "fi" }),
										Type = Data.Pick(fd, new string[] { "type" }),
										Mask = (fd.ContainsKey("mask") ? Data.S(fd["mask"]) : "FF"),
										ByteStart = (fd.ContainsKey("byteStart") ? Convert.ToInt32(fd["byteStart"]) : 0)
									};
									if (fd.ContainsKey("options"))
									{
										foreach (object oo in Data.Arr(fd["options"]))
										{
											Dictionary<string, object> od = Data.D(oo);
											if (od != null)
											{
												field.Options.Add(new Opt { En = Data.Pick(od, new string[] { "en", "name" }), Fi = Data.Pick(od, new string[] { "fi" }), Val = Data.Pick(od, new string[] { "val" }) });
											}
										}
									}
									field.NormalizePsaRe();
									zone.Fields.Add(field);
								}
							}
							zlist.Add(zone);
						}
					}
					Data.Can2004[pe.Key] = zlist;
				}
			}
			catch
			{
			}
		}

		// Token: 0x0400001A RID: 26
		public static int[] Sec1 = new int[]
		{
			178,
			63,
			170
		};

		// Token: 0x0400001B RID: 27
		public static int[] Sec2 = new int[]
		{
			177,
			2,
			171
		};
	}
}
