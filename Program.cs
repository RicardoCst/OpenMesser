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
[assembly: AssemblyVersion("0.0.0.0")]
[assembly: CompilationRelaxations(8)]
[assembly: RuntimeCompatibility(WrapNonExceptionThrows = true)]
namespace ZoneTool
{
	// Token: 0x02000016 RID: 22
	internal static class Program
	{
		// Token: 0x060000AD RID: 173 RVA: 0x0000C4C8 File Offset: 0x0000A6C8
		[STAThread]
		private static int Main(string[] args)
		{
			bool smoke = args != null && args.Contains("--smoke-test");
			Application.EnableVisualStyles(); Application.SetUnhandledExceptionMode(UnhandledExceptionMode.CatchException); Application.ThreadException += delegate(object s, System.Threading.ThreadExceptionEventArgs e) { MessageBox.Show(e.Exception.ToString(), AppInfo.Name); };
			Application.SetCompatibleTextRenderingDefault(false);
			try
			{
				Data.Load(Plat.Res("zones.json"));
			}
			catch (Exception ex)
			{
				if (smoke) { Console.Error.WriteLine("SMOKE FAIL zones.json: " + ex); return 2; }
				MessageBox.Show("zones.json: " + ex.Message, AppInfo.Name, MessageBoxButtons.OK, MessageBoxIcon.Hand);
				return 1;
			}
			try
			{
				Data.LoadDtc(Plat.Res("dtc.json"));
			}
			catch
			{
			}
			// Optional data files, each on its own: one broken file used to skip all the ones after it.
			try { Data.LoadOverlay(Plat.Res("diagbox_overlay.json")); } catch { }
			try { Data.LoadCan2004(Plat.Res("can2004-zones.json")); } catch { }
			try { Data.LoadCan2004(Plat.Res("bsi-open-zones.json")); } catch { }
			try { Data.LoadMappedParams(Plat.Res("bsi-mapped-params.json")); } catch { }
			try { Bsi2004Variants.Load(Plat.Res("bsi2004-variants.json")); } catch { }
			Cfg.Load();
			Txt.Load();
			Txt.Use((Cfg.Lang.Length > 0) ? Cfg.Lang : Txt.OfSystem());
			// Packs in the user's data folder come on top of the ones that belong to the program.
			Cars.Load(Path.Combine(Plat.AppDir, "packs"), Path.Combine(Plat.DataDir, "packs"));
			Cars.Current = Cars.Find(Cfg.Car) ?? Cars.All.Find(delegate(CarPack p) { return p.Private; }) ?? Cars.AnyCar;
			Data.Modules = MainList.For(Data.Modules, Cars.Current);
			if (smoke)
			{
				// CI check: build the whole UI on a (virtual) X display, show it briefly, exit.
				try
				{
					MainForm f = new MainForm();
					System.Windows.Forms.Timer t = new System.Windows.Forms.Timer { Interval = 3000 };
					t.Tick += delegate { t.Stop(); f.Close(); };
					f.Shown += delegate { t.Start(); };
					Application.Run(f);
					Console.WriteLine("SMOKE OK cars=" + Cars.All.Count + " " + Cars.Problems + " car=" + Cars.Current.Name + " modules=" + Data.Modules.Count + " ports=" + string.Join(",", Plat.PortNames()) + " data=" + Plat.DataDir);
					return 0;
				}
				catch (Exception ex2)
				{
					Console.Error.WriteLine("SMOKE FAIL " + ex2);
					return 3;
				}
			}
			Application.Run(new MainForm());
			return 0;
		}
	}
}
