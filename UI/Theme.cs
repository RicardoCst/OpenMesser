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
	// Token: 0x02000011 RID: 17
	internal static class Flags
	{
		// Token: 0x06000058 RID: 88 RVA: 0x00004718 File Offset: 0x00002918
		public static Bitmap Fi()
		{
			Bitmap bitmap = new Bitmap(28, 18);
			using (Graphics graphics = Graphics.FromImage(bitmap))
			{
				graphics.Clear(Color.White);
				using (SolidBrush solidBrush = new SolidBrush(Color.FromArgb(0, 53, 128)))
				{
					graphics.FillRectangle(solidBrush, 8, 0, 5, 18);
					graphics.FillRectangle(solidBrush, 0, 7, 28, 5);
				}
				graphics.DrawRectangle(Pens.Silver, 0, 0, 27, 17);
			}
			return bitmap;
		}

		// Token: 0x06000059 RID: 89 RVA: 0x000047D4 File Offset: 0x000029D4
		public static Bitmap Gb()
		{
			Bitmap bitmap = new Bitmap(28, 18);
			using (Graphics graphics = Graphics.FromImage(bitmap))
			{
				graphics.SmoothingMode = SmoothingMode.AntiAlias;
				graphics.Clear(Color.FromArgb(0, 33, 113));
				Pen pen = new Pen(Color.White, 5f);
				Pen pen2 = new Pen(Color.FromArgb(200, 16, 46), 2f);
				graphics.DrawLine(pen, 0, 0, 28, 18);
				graphics.DrawLine(pen, 28, 0, 0, 18);
				graphics.DrawLine(pen2, 0, 0, 28, 18);
				graphics.DrawLine(pen2, 28, 0, 0, 18);
				graphics.FillRectangle(Brushes.White, 10, 0, 8, 18);
				graphics.FillRectangle(Brushes.White, 0, 5, 28, 8);
				using (SolidBrush solidBrush = new SolidBrush(Color.FromArgb(200, 16, 46)))
				{
					graphics.FillRectangle(solidBrush, 12, 0, 4, 18);
					graphics.FillRectangle(solidBrush, 0, 7, 28, 4);
				}
				pen.Dispose();
				pen2.Dispose();
				graphics.DrawRectangle(Pens.Silver, 0, 0, 27, 17);
			}
			return bitmap;
		}

		// Token: 0x0600005A RID: 90 RVA: 0x00004950 File Offset: 0x00002B50
		public static Bitmap Dim(Bitmap src)
		{
			Bitmap bitmap = new Bitmap(src.Width, src.Height);
			using (Graphics graphics = Graphics.FromImage(bitmap))
			{
				ColorMatrix colorMatrix = new ColorMatrix();
				colorMatrix.Matrix33 = 0.3f;
				ImageAttributes imageAttributes = new ImageAttributes();
				imageAttributes.SetColorMatrix(colorMatrix);
				graphics.DrawImage(src, new Rectangle(0, 0, src.Width, src.Height), 0, 0, src.Width, src.Height, GraphicsUnit.Pixel, imageAttributes);
			}
			return bitmap;
		}
	}
	// Token: 0x02000013 RID: 19
	internal static class Theme
	{
		// Rows of a dark list drawn by hand: Windows shows the picked row of a list without focus in light grey,
		// where light text can't be read. green: which cell stands out.
		public static void DarkList(ListView l, Func<ListViewItem, int, bool> green)
		{
			l.OwnerDraw = true;
			l.DrawColumnHeader += delegate(object s, DrawListViewColumnHeaderEventArgs e) { e.DrawDefault = true; };
			l.DrawItem += delegate(object s, DrawListViewItemEventArgs e) { };
			l.DrawSubItem += delegate(object s, DrawListViewSubItemEventArgs e)
			{
				bool picked = e.Item.Selected;
				Rectangle r = new Rectangle(e.Bounds.Left, e.Bounds.Top, l.Columns[e.ColumnIndex].Width, e.Bounds.Height);
				using (SolidBrush b = new SolidBrush(picked ? Theme.Blue : l.BackColor)) { e.Graphics.FillRectangle(b, r); }
				r.X += 3;
				r.Width -= 4;
				TextRenderer.DrawText(e.Graphics, e.SubItem.Text, l.Font, r, picked ? Color.White : green(e.Item, e.ColumnIndex) ? Theme.Green : l.ForeColor, TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix);
			};
		}

		// Token: 0x0600005C RID: 92 RVA: 0x00004A10 File Offset: 0x00002C10
		// Fonts are GDI objects; one shared instance per size instead of a new one per text box.
		private static readonly Dictionary<float, Font> monoCache = new Dictionary<float, Font>();
		public static Font Mono(float s)
		{
			lock (Theme.monoCache)
			{
				Font f;
				if (!Theme.monoCache.TryGetValue(s, out f)) { f = new Font(Plat.MonoFont, s); Theme.monoCache[s] = f; }
				return f;
			}
		}

		// Token: 0x0600005D RID: 93 RVA: 0x00004A30 File Offset: 0x00002C30
		public static void Btn(Button b, Color accent, Color fore)
		{
			b.FlatStyle = FlatStyle.Flat;
			b.BackColor = accent;
			b.ForeColor = fore;
			b.FlatAppearance.BorderSize = ((accent == Theme.Card) ? 1 : 0);
			b.FlatAppearance.BorderColor = Theme.Border;
			b.FlatAppearance.MouseOverBackColor = ControlPaint.Light(accent, 0.15f);
			b.FlatAppearance.MouseDownBackColor = ControlPaint.Dark(accent, 0.05f);
			b.Font = new Font(Plat.UiFont, 8.5f, FontStyle.Bold);
			b.Cursor = Cursors.Hand;
			Theme.Round(b, 8);
		}

		// Token: 0x0600005E RID: 94 RVA: 0x00004ADE File Offset: 0x00002CDE
		public static void Round(Control c, int r)
		{
			c.Resize -= Theme.RoundOnResize;
			c.Resize += Theme.RoundOnResize;
			c.Tag = r;
			Theme.SetRound(c, r);
		}

		// Token: 0x0600005F RID: 95 RVA: 0x00004B1C File Offset: 0x00002D1C
		private static void RoundOnResize(object s, EventArgs e)
		{
			Control control = (Control)s;
			if (control.Tag is int)
			{
				Theme.SetRound(control, (int)control.Tag);
			}
		}

		// Token: 0x06000060 RID: 96 RVA: 0x00004B58 File Offset: 0x00002D58
		private static void SetRound(Control c, int r)
		{
			if (c.Width > r && c.Height > r)
			{
				int width = c.Width;
				int height = c.Height;
				using (GraphicsPath graphicsPath = new GraphicsPath())
				{
					graphicsPath.AddArc(0, 0, r, r, 180f, 90f);
					graphicsPath.AddArc(width - r - 1, 0, r, r, 270f, 90f);
					graphicsPath.AddArc(width - r - 1, height - r - 1, r, r, 0f, 90f);
					graphicsPath.AddArc(0, height - r - 1, r, r, 90f, 90f);
					graphicsPath.CloseAllFigures();
					// Free the previous region: this runs on every resize.
					Region old = c.Region;
					c.Region = new Region(graphicsPath);
					if (old != null) { old.Dispose(); }
				}
			}
		}

		// Token: 0x04000035 RID: 53
		public static readonly Color Bg = Color.FromArgb(24, 34, 54);

		// Token: 0x04000036 RID: 54
		public static readonly Color Panel = Color.FromArgb(31, 43, 64);

		// Token: 0x04000037 RID: 55
		public static readonly Color Card = Color.FromArgb(42, 56, 81);

		public static readonly Color Input = Color.FromArgb(20, 29, 48);

		// Token: 0x04000038 RID: 56
		public static readonly Color Border = Color.FromArgb(58, 75, 102);

		// Token: 0x04000039 RID: 57
		public static readonly Color Text = Color.FromArgb(230, 237, 245);

		// Token: 0x0400003A RID: 58
		public static readonly Color Sub = Color.FromArgb(159, 176, 197);

		// Token: 0x0400003B RID: 59
		public static readonly Color Blue = Color.FromArgb(37, 99, 235);

		// Token: 0x0400003C RID: 60
		public static readonly Color Cyan = Color.FromArgb(56, 189, 248);

		// Token: 0x0400003D RID: 61
		public static readonly Color Green = Color.FromArgb(34, 197, 94);

		// Token: 0x0400003E RID: 62
		public static readonly Color Amber = Color.FromArgb(245, 158, 11);

		// Token: 0x0400003F RID: 63
		public static readonly Color Red = Color.FromArgb(239, 68, 68);
	}
	// Token: 0x02000014 RID: 20
	internal class DarkMenu : ProfessionalColorTable
	{
		// Token: 0x1700000C RID: 12
		// (get) Token: 0x06000062 RID: 98 RVA: 0x00004CF8 File Offset: 0x00002EF8
		public override Color MenuItemSelected
		{
			get
			{
				return Theme.Card;
			}
		}

		// Token: 0x1700000D RID: 13
		// (get) Token: 0x06000063 RID: 99 RVA: 0x00004D10 File Offset: 0x00002F10
		public override Color MenuItemBorder
		{
			get
			{
				return Theme.Border;
			}
		}

		// Token: 0x1700000E RID: 14
		// (get) Token: 0x06000064 RID: 100 RVA: 0x00004D28 File Offset: 0x00002F28
		public override Color MenuBorder
		{
			get
			{
				return Theme.Border;
			}
		}

		// Token: 0x1700000F RID: 15
		// (get) Token: 0x06000065 RID: 101 RVA: 0x00004D40 File Offset: 0x00002F40
		public override Color ToolStripDropDownBackground
		{
			get
			{
				return Theme.Panel;
			}
		}

		// Token: 0x17000010 RID: 16
		// (get) Token: 0x06000066 RID: 102 RVA: 0x00004D58 File Offset: 0x00002F58
		public override Color ImageMarginGradientBegin
		{
			get
			{
				return Theme.Panel;
			}
		}

		// Token: 0x17000011 RID: 17
		// (get) Token: 0x06000067 RID: 103 RVA: 0x00004D70 File Offset: 0x00002F70
		public override Color ImageMarginGradientMiddle
		{
			get
			{
				return Theme.Panel;
			}
		}

		// Token: 0x17000012 RID: 18
		// (get) Token: 0x06000068 RID: 104 RVA: 0x00004D88 File Offset: 0x00002F88
		public override Color ImageMarginGradientEnd
		{
			get
			{
				return Theme.Panel;
			}
		}

		// Token: 0x17000013 RID: 19
		// (get) Token: 0x06000069 RID: 105 RVA: 0x00004DA0 File Offset: 0x00002FA0
		public override Color MenuItemSelectedGradientBegin
		{
			get
			{
				return Theme.Card;
			}
		}

		// Token: 0x17000014 RID: 20
		// (get) Token: 0x0600006A RID: 106 RVA: 0x00004DB8 File Offset: 0x00002FB8
		public override Color MenuItemSelectedGradientEnd
		{
			get
			{
				return Theme.Card;
			}
		}

		// Token: 0x17000015 RID: 21
		// (get) Token: 0x0600006B RID: 107 RVA: 0x00004DD0 File Offset: 0x00002FD0
		public override Color MenuItemPressedGradientBegin
		{
			get
			{
				return Theme.Panel;
			}
		}

		// Token: 0x17000016 RID: 22
		// (get) Token: 0x0600006C RID: 108 RVA: 0x00004DE8 File Offset: 0x00002FE8
		public override Color MenuItemPressedGradientEnd
		{
			get
			{
				return Theme.Panel;
			}
		}
	}
}
