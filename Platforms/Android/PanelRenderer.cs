using System;
using System.Collections.Generic;
using Android.Graphics;

namespace HaAodPanel.Droid
{
    // Draws a Layout on a transparent canvas. Design coordinates are for a 1080 px wide screen
    // (block width 800) and scaled by `scale`; blocks flow top to bottom, tiles 2-up when columns <= 6.
    // Dark theme for OLED: only text, rings and thin lines emit light.
    public class PanelRenderer
    {
        const float W = 800f;

        static readonly Color White = Color.Rgb(245, 245, 245);
        static readonly Color Gray = Color.Rgb(190, 190, 190);
        static readonly Color Dim = Color.Rgb(140, 140, 140);
        static readonly Color Track = Color.Rgb(60, 60, 60);
        static readonly Color Green = Color.Rgb(120, 225, 155);
        static readonly Color Amber = Color.Rgb(250, 190, 80);
        static readonly Color Red = Color.Rgb(255, 110, 95);
        static readonly Color Blue = Color.Rgb(110, 190, 250);
        static readonly Color BarTrack = Color.Rgb(38, 38, 38);
        static readonly Color DevBlue = Color.Rgb(70, 125, 185);
        static readonly Color DevGreen = Color.Rgb(90, 170, 115);
        static readonly Color DevAmber = Color.Rgb(190, 145, 60);
        static readonly Color DevRed = Color.Rgb(200, 85, 75);

        readonly Typeface regular = Typeface.Create("sans-serif", TypefaceStyle.Normal);
        readonly Typeface medium = Typeface.Create("sans-serif-medium", TypefaceStyle.Normal);
        readonly Paint text = new Paint(PaintFlags.AntiAlias);
        readonly Paint stroke = new Paint(PaintFlags.AntiAlias);
        readonly Paint fill = new Paint(PaintFlags.AntiAlias);
        float k = 1f;

        public void Clear(Canvas c) => c.DrawColor(Color.Transparent, PorterDuff.Mode.Clear);

        // Returns the height used, in canvas pixels.
        public float Draw(Canvas c, Layout layout, Dictionary<string, EntityState> s, float brightness, float scale,
                          float dx, float dy, float maxHeight, string footer, bool preview)
        {
            k = Math.Clamp(brightness, 0.1f, 1f);
            Clear(c);
            if (preview) c.DrawColor(Color.Black);
            c.Save();
            c.Translate((c.Width - W * scale) / 2f + dx, 30f * scale + dy);
            c.Scale(scale, scale);
            var limit = maxHeight / scale;

            float y = 0;
            if (layout == null || layout.ErrorText != null)
            {
                SetText(regular, 32, Amber);
                c.DrawText(layout?.ErrorText ?? "no dashboard", 0, 40, text);
                y = 60;
            }
            else
            {
                var blocks = layout.Blocks;
                for (var i = 0; i < blocks.Count; i++)
                {
                    if (y > limit - 40) break;
                    var b = blocks[i];
                    switch (b)
                    {
                        case RingBlock r:
                            y = DrawRing(c, r, s, y);
                            break;
                        case TileBlock t:
                            // pair with the next tile when both are half width
                            if (t.Columns <= 6 && i + 1 < blocks.Count && blocks[i + 1] is TileBlock t2 && t2.Columns <= 6)
                            {
                                var y1 = DrawTile(c, t, s, 0, y);
                                var y2 = DrawTile(c, t2, s, 430, y);
                                y = Math.Max(y1, y2);
                                i++;
                            }
                            else y = DrawTile(c, t, s, 0, y);
                            break;
                        case BarsBlock bars:
                            y = DrawBars(c, bars, s, y, limit);
                            break;
                        case HeadingBlock h:
                            y += 56;
                            Label(c, h.Text.ToUpperInvariant(), 0, y);
                            y += 6;
                            break;
                        case DividerBlock _:
                            y += 24;
                            Line(c, y);
                            break;
                        case TextBlock tb:
                            y += 48;
                            SetText(regular, 34, Gray);
                            c.DrawText(FirstLine(tb.Rendered ?? ""), 0, y, text);
                            y += 10;
                            break;
                    }
                }
            }

            if (!string.IsNullOrEmpty(footer))
            {
                y += 64;
                SetText(regular, 30, Amber);
                text.TextAlign = Paint.Align.Center;
                c.DrawText(footer, W / 2f, y, text);
                text.TextAlign = Paint.Align.Left;
            }
            c.Restore();
            return (y + 30) * scale;
        }

        // ---------- blocks ----------

        float DrawRing(Canvas c, RingBlock r, Dictionary<string, EntityState> s, float y)
        {
            float cx = 100, radius = 92, cy = y + 105 + 10;
            var v = Values.Num(s, r.Entity);
            double? pct = v is double vv && r.Max > r.Min ? (vv - r.Min) / (r.Max - r.Min) * 100 : null;
            var col = Blue;
            if (v is double val && r.Severity.Count > 0)
            {
                foreach (var sv in r.Severity) if (val >= sv.From) col = Named(sv.Color);
            }
            else if (pct is double p0) col = p0 >= 50 ? Green : p0 >= 25 ? Amber : Red;
            Ring(c, cx, cy, radius, pct, v, col);

            float rx = 250;
            if (r.SideEntity != null)
            {
                var sv = Values.Num(s, r.SideEntity, r.SideAttribute);
                var unit = r.SideUnit ?? Values.Unit(s, r.SideEntity) ?? "";
                if (sv is double sd)
                {
                    var hasWords = r.WordPos != null || r.WordNeg != null || r.WordZero != null;
                    var word = sd > 5 ? r.WordPos : sd < -5 ? r.WordNeg : r.WordZero;
                    var wc = !hasWords ? White : sd > 5 ? Green : sd < -5 ? Amber : Gray;
                    Value(c, rx, cy + (hasWords ? 22 : 42), Values.Fmt(hasWords ? Math.Abs(sd) : sd, r.SideDecimals ?? 0), unit, wc);
                    if (hasWords && !string.IsNullOrEmpty(word))
                    {
                        SetText(regular, 42, wc);
                        c.DrawText(word, rx + 4, cy + 80, text);
                    }
                }
                else Value(c, rx, cy + 42, "—", null, Gray);
            }
            else if (r.Label != null)
            {
                Label(c, r.Label.ToUpperInvariant(), rx, cy - 40);
                var unit = Values.Unit(s, r.Entity) ?? "";
                Value(c, rx, cy + 42, v is double d ? Values.Fmt(d) : "—", unit, White);
            }
            return y + 235;
        }

        float DrawTile(Canvas c, TileBlock t, Dictionary<string, EntityState> s, float x, float y)
        {
            var ty = y + 56;
            var name = (t.Name ?? Values.FriendlyName(s, t.Entity) ?? "").ToUpperInvariant();
            var ix = x;
            if (t.Icon != null) { Icon(c, t.Icon, x + 22, ty - 10, Gray); ix = x + 62; }
            Label(c, name, ix, ty);
            var v = Values.Num(s, t.Entity, t.Attribute);
            var unit = t.Unit ?? Values.Unit(s, t.Entity) ?? "";
            if (v is double d)
            {
                var col = White;
                foreach (var th in t.Thresholds) if (d >= th.From) col = Named(th.Color);
                if (unit == "°C" || unit == "°F") { SetText(regular, 84, col); c.DrawText(Values.Fmt(d, t.Decimals ?? 1) + "°", x, ty + 100, text); }
                else Value(c, x, ty + 100, Values.Fmt(d, t.Decimals ?? -1), unit, col, 84);
            }
            else
            {
                var txt = Values.Text(s, t.Entity, t.Attribute) ?? "—";
                SetText(regular, txt.Length > 8 ? 48 : 68, White);
                c.DrawText(txt, x, ty + 100, text);
            }
            return ty + 135;
        }

        float DrawBars(Canvas c, BarsBlock b, Dictionary<string, EntityState> s, float y, float limit)
        {
            if (b.Title != null)
            {
                y += 56;
                Label(c, b.Title.ToUpperInvariant(), 0, y);
                y += 6;
            }
            const float BarFrom = 270f, BarTo = 650f;
            foreach (var it in b.Items)
            {
                if (y > limit - 70) break;
                if (it.Entity == null) { y += 24; Line(c, y); continue; }
                y += 66;
                SetText(regular, 34, Gray);
                c.DrawText(it.Name ?? Values.FriendlyName(s, it.Entity), 0, y, text);
                var lv = Values.Num(s, it.Entity);
                var charging = Values.Text(s, it.StateEntity) == "charging";
                var pct = lv is double l ? Values.Fmt(Math.Clamp(l, 0, 100), 0) + "%" : "—";
                SetText(medium, 34, White);
                text.TextAlign = Paint.Align.Right;
                c.DrawText(pct, W, y, text);
                var pw = text.MeasureText(pct);
                text.TextAlign = Paint.Align.Left;
                if (charging) Bolt(c, W - pw - 20, y - 12, Green);
                Bar(c, BarFrom, y - 15, BarTo - BarFrom, 100, BarTrack);
                if (lv is double lev && lev > 0)
                {
                    var col = charging ? DevGreen : lev <= b.Low ? DevRed : lev <= b.Warn ? DevAmber : DevBlue;
                    Bar(c, BarFrom, y - 15, BarTo - BarFrom, Math.Clamp(lev, 0, 100), col);
                }
            }
            return y;
        }

        // ---------- elements ----------

        void Ring(Canvas c, float cx, float cy, float r, double? pct, double? value, Color col)
        {
            UseStroke(Track, 16f);
            c.DrawCircle(cx, cy, r, stroke);
            if (pct is double v)
            {
                var sweep = (float)(360.0 * Math.Clamp(v, 0, 100) / 100.0);
                if (sweep > 0.5f)
                {
                    UseStroke(col, 16f);
                    c.DrawArc(new RectF(cx - r, cy - r, cx + r, cy + r), -90f, sweep, false, stroke);
                }
            }
            var num = value is double n ? Values.Fmt(n, 0) : "—";
            SetText(regular, 76, White);
            var nw = text.MeasureText(num);
            SetText(regular, 32, Gray);
            var sw = pct != null ? text.MeasureText("%") + 4 : 0;
            var start = cx - (nw + sw) / 2f;
            SetText(regular, 76, White);
            c.DrawText(num, start, cy + 30, text);
            if (pct != null)
            {
                SetText(regular, 32, Gray);
                c.DrawText("%", start + nw + 4, cy + 30, text);
            }
        }

        void Value(Canvas c, float x, float baseline, string value, string unit, Color color, float size = 116)
        {
            SetText(regular, size, color);
            c.DrawText(value, x, baseline, text);
            if (string.IsNullOrEmpty(unit)) return;
            var w = text.MeasureText(value);
            SetText(regular, size * 0.38f, Gray);
            c.DrawText(unit, x + w + 12, baseline, text);
        }

        void Label(Canvas c, string s, float x, float baseline)
        {
            SetText(medium, 28, Dim);
            text.LetterSpacing = 0.14f;
            c.DrawText(s, x, baseline, text);
            text.LetterSpacing = 0f;
        }

        void Line(Canvas c, float y)
        {
            UseStroke(Track, 3f);
            c.DrawLine(0, y, W, y, stroke);
        }

        void Bar(Canvas c, float x, float y, float w, double pct, Color col)
        {
            var len = (float)Math.Max(6, w * pct / 100.0);
            fill.SetStyle(Paint.Style.Fill);
            Use(fill, col);
            c.DrawRoundRect(new RectF(x, y, x + len, y + 6), 3, 3, fill);
        }

        static string FirstLine(string s)
        {
            var i = s.IndexOf('\n');
            return (i >= 0 ? s.Substring(0, i) : s).Trim();
        }

        static Color Named(string name)
        {
            switch (name)
            {
                case "red": return Red;
                case "yellow": case "amber": case "orange": return Amber;
                case "green": return Green;
                case "blue": return Blue;
                case "white": return White;
                case "gray": case "grey": return Gray;
            }
            if (name != null && name.StartsWith("#"))
            {
                try { return Color.ParseColor(name); } catch { }
            }
            return Gray;
        }

        // A few mdi icons drawn by hand; unknown icons draw a dot
        void Icon(Canvas c, string mdi, float cx, float cy, Color col)
        {
            UseStroke(col, 4.5f);
            switch (mdi)
            {
                case "mdi:home":
                case "mdi:home-outline":
                case "mdi:home-thermometer":
                case "mdi:home-thermometer-outline":
                    using (var p = new Path())
                    {
                        p.MoveTo(cx - 20, cy - 2); p.LineTo(cx, cy - 20); p.LineTo(cx + 20, cy - 2);
                        c.DrawPath(p, stroke);
                    }
                    using (var p = new Path())
                    {
                        p.MoveTo(cx - 14, cy - 7); p.LineTo(cx - 14, cy + 18); p.LineTo(cx + 14, cy + 18); p.LineTo(cx + 14, cy - 7);
                        c.DrawPath(p, stroke);
                    }
                    break;
                case "mdi:pine-tree":
                case "mdi:tree":
                case "mdi:tree-outline":
                    using (var p = new Path())
                    {
                        p.MoveTo(cx, cy - 22); p.LineTo(cx + 17, cy + 8); p.LineTo(cx - 17, cy + 8); p.Close();
                        c.DrawPath(p, stroke);
                    }
                    c.DrawLine(cx, cy + 8, cx, cy + 20, stroke);
                    break;
                case "mdi:thermometer":
                    c.DrawLine(cx, cy - 20, cx, cy + 4, stroke);
                    c.DrawCircle(cx, cy + 12, 9, stroke);
                    break;
                case "mdi:white-balance-sunny":
                case "mdi:weather-sunny":
                case "mdi:solar-power":
                    c.DrawCircle(cx, cy, 10, stroke);
                    for (var i = 0; i < 8; i++)
                    {
                        var a = i * Math.PI / 4;
                        float co = (float)Math.Cos(a), si = (float)Math.Sin(a);
                        c.DrawLine(cx + co * 17, cy + si * 17, cx + co * 24, cy + si * 24, stroke);
                    }
                    break;
                case "mdi:water":
                case "mdi:water-outline":
                    using (var p = new Path())
                    {
                        p.MoveTo(cx, cy - 24);
                        p.QuadTo(cx + 16, cy - 5, cx + 16, cy + 7);
                        p.ArcTo(new RectF(cx - 16, cy - 9, cx + 16, cy + 23), 0f, 180f, false);
                        p.QuadTo(cx - 16, cy - 5, cx, cy - 24);
                        p.Close();
                        c.DrawPath(p, stroke);
                    }
                    break;
                case "mdi:fire":
                case "mdi:radiator":
                    using (var p = new Path())
                    {
                        p.MoveTo(cx, cy - 26);
                        p.CubicTo(cx + 6, cy - 12, cx + 19, cy - 4, cx + 17, cy + 10);
                        p.CubicTo(cx + 15, cy + 22, cx + 6, cy + 26, cx, cy + 26);
                        p.CubicTo(cx - 8, cy + 26, cx - 17, cy + 20, cx - 17, cy + 8);
                        p.CubicTo(cx - 17, cy - 2, cx - 10, cy - 8, cx - 7, cy - 14);
                        p.CubicTo(cx - 4, cy - 6, cx - 2, cy - 4, cx + 1, cy - 4);
                        p.CubicTo(cx + 2, cy - 12, cx - 1, cy - 20, cx, cy - 26);
                        p.Close();
                        c.DrawPath(p, stroke);
                    }
                    break;
                default:
                    fill.SetStyle(Paint.Style.Fill);
                    Use(fill, col);
                    c.DrawCircle(cx, cy, 7, fill);
                    break;
            }
        }

        void Bolt(Canvas c, float cx, float cy, Color col)
        {
            fill.SetStyle(Paint.Style.Fill);
            Use(fill, col);
            using (var p = new Path())
            {
                p.MoveTo(cx + 4, cy - 14); p.LineTo(cx - 8, cy + 2); p.LineTo(cx, cy + 2);
                p.LineTo(cx - 4, cy + 14); p.LineTo(cx + 8, cy - 2); p.LineTo(cx, cy - 2); p.Close();
                c.DrawPath(p, fill);
            }
        }

        // ---------- paints ----------

        void Use(Paint p, Color col)
        {
            p.Color = col;
            p.Alpha = (int)(255 * k);
        }

        void UseStroke(Color col, float width)
        {
            stroke.SetStyle(Paint.Style.Stroke);
            stroke.StrokeWidth = width;
            stroke.StrokeCap = Paint.Cap.Round;
            stroke.StrokeJoin = Paint.Join.Round;
            Use(stroke, col);
        }

        void SetText(Typeface tf, float size, Color col)
        {
            text.SetStyle(Paint.Style.Fill);
            text.SetTypeface(tf);
            text.TextSize = size;
            text.TextAlign = Paint.Align.Left;
            text.LetterSpacing = 0f;
            Use(text, col);
        }
    }
}
