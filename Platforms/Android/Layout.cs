using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text.Json;

namespace HaAodPanel.Droid
{
    // What the panel draws, parsed from a Lovelace dashboard config. Supported cards:
    //   gauge     → ring with the value in %, severity → colors; name = "entity|pos|neg|zero"
    //               shows that entity's value next to the ring and a word chosen by its sign
    //   tile      → big value with a label (two per row when grid_options.columns <= 6);
    //               state_content: attribute name shows that attribute instead of the state
    //   entities  → one bar per entity (0-100), charging state from <id with battery_state>
    //   heading   → small spaced label
    //   markdown  → one line of text rendered by HA (Jinja allowed)
    //   divider (inside entities), vertical-stack / horizontal-stack / grid (flattened)
    //   custom:aod-ring / aod-value / aod-bars / aod-text / aod-heading / aod-divider (ha-aod-cards): the same
    //   blocks with explicit unit, decimals, thresholds [{from, color}], words by sign, bar thresholds low / warn
    // Everything else is skipped.
    public abstract class Block
    {
        public int Columns = 12;               // of 12, from grid_options
        public virtual IEnumerable<string> EntityIds() { yield break; }
    }

    public class RingBlock : Block
    {
        public string Entity;                  // 0..100 or min..max
        public double Min = 0, Max = 100;
        public List<(double From, string Color)> Severity = new List<(double, string)>();
        public string SideEntity;              // value next to the ring
        public string SideAttribute;
        public string SideUnit;                // null = unit of the entity
        public int? SideDecimals;
        public string WordPos, WordNeg, WordZero;
        public string Label;                   // plain name (when name is not an entity)
        public override IEnumerable<string> EntityIds()
        {
            yield return Entity;
            if (SideEntity != null) yield return SideEntity;
        }
    }

    public class TileBlock : Block
    {
        public string Entity, Attribute, Name, Icon, Unit;
        public int? Decimals;
        public List<(double From, string Color)> Thresholds = new List<(double, string)>();
        public override IEnumerable<string> EntityIds() { yield return Entity; }
    }

    public class BarsBlock : Block
    {
        public string Title;
        public double Low = 15, Warn = 40;    // red / amber at or below
        public List<(string Entity, string Name, string StateEntity)> Items = new List<(string, string, string)>();
        public override IEnumerable<string> EntityIds()
        {
            foreach (var i in Items)
            {
                yield return i.Entity;
                if (i.StateEntity != null) yield return i.StateEntity;
            }
        }
    }

    public class HeadingBlock : Block { public string Text; }
    public class DividerBlock : Block { }

    public class TextBlock : Block
    {
        public string Template;                // markdown content, rendered by HA
        public string Rendered;                // last result
    }

    public class Layout
    {
        public List<Block> Blocks = new List<Block>();
        public HashSet<string> Entities = new HashSet<string>();
        public string ErrorText;

        public static Layout Error(string text) => new Layout { ErrorText = text };

        public static Layout Parse(JsonElement config, string viewPath)
        {
            var l = new Layout();
            if (!config.TryGetProperty("views", out var views) || views.ValueKind != JsonValueKind.Array || views.GetArrayLength() == 0)
            {
                l.ErrorText = "dashboard has no views";
                return l;
            }
            JsonElement view = views[0];
            if (!string.IsNullOrEmpty(viewPath))
            {
                var found = false;
                foreach (var v in views.EnumerateArray())
                    if (v.TryGetProperty("path", out var p) && p.ValueKind == JsonValueKind.String && p.GetString() == viewPath)
                    { view = v; found = true; break; }
                if (!found) l.ErrorText = "view not found: " + viewPath;
            }

            if (view.TryGetProperty("sections", out var sections) && sections.ValueKind == JsonValueKind.Array)
                foreach (var s in sections.EnumerateArray())
                {
                    if (s.TryGetProperty("title", out var st) && st.ValueKind == JsonValueKind.String && st.GetString() != "")
                        l.Blocks.Add(new HeadingBlock { Text = st.GetString() });
                    if (s.TryGetProperty("cards", out var cards)) l.AddCards(cards);
                }
            if (view.TryGetProperty("cards", out var vcards)) l.AddCards(vcards);

            foreach (var b in l.Blocks)
                foreach (var e in b.EntityIds())
                    if (!string.IsNullOrEmpty(e)) l.Entities.Add(e);
            return l;
        }

        void AddCards(JsonElement cards)
        {
            if (cards.ValueKind != JsonValueKind.Array) return;
            foreach (var c in cards.EnumerateArray()) AddCard(c);
        }

        void AddCard(JsonElement c)
        {
            if (c.ValueKind != JsonValueKind.Object) return;
            var type = S(c, "type") ?? "";
            Block b = null;
            switch (type)
            {
                case "gauge":
                    b = ParseGauge(c);
                    break;
                case "custom:aod-ring":
                    b = ParseAodRing(c);
                    break;
                case "custom:aod-value":
                    if (S(c, "entity") == null) return;
                    b = new TileBlock
                    {
                        Entity = S(c, "entity"), Attribute = S(c, "attribute"), Name = S(c, "name"), Icon = S(c, "icon"),
                        Unit = S(c, "unit"), Decimals = I(c, "decimals"), Thresholds = Thresholds(c)
                    };
                    break;
                case "custom:aod-bars":
                    b = ParseEntities(c);
                    if (b is BarsBlock bb) { bb.Low = N(c, "low") ?? 15; bb.Warn = N(c, "warn") ?? 40; }
                    break;
                case "custom:aod-heading":
                    b = new HeadingBlock { Text = S(c, "heading") ?? "" };
                    break;
                case "custom:aod-text":
                    b = new TextBlock { Template = S(c, "content") ?? "" };
                    break;
                case "custom:aod-divider":
                    b = new DividerBlock();
                    break;
                case "tile":
                case "entity":
                case "sensor":
                    if (S(c, "entity") == null) return;
                    b = new TileBlock
                    {
                        Entity = S(c, "entity"),
                        Name = S(c, "name"),
                        Icon = S(c, "icon"),
                        Attribute = S(c, "attribute") ?? AttributeFromStateContent(c)
                    };
                    break;
                case "entities":
                    b = ParseEntities(c);
                    break;
                case "heading":
                    b = new HeadingBlock { Text = S(c, "heading") ?? S(c, "title") ?? "" };
                    break;
                case "markdown":
                    b = new TextBlock { Template = S(c, "content") ?? "" };
                    break;
                case "divider":
                    b = new DividerBlock();
                    break;
                case "vertical-stack":
                case "horizontal-stack":
                case "grid":
                    if (c.TryGetProperty("cards", out var inner)) AddCards(inner);
                    return;
                default:
                    return;
            }
            if (b == null) return;
            if (c.TryGetProperty("grid_options", out var go) && go.ValueKind == JsonValueKind.Object &&
                go.TryGetProperty("columns", out var col) && col.ValueKind == JsonValueKind.Number)
                b.Columns = Math.Clamp(col.GetInt32(), 1, 12);
            Blocks.Add(b);
        }

        static RingBlock ParseGauge(JsonElement c)
        {
            var entity = S(c, "entity");
            if (entity == null) return null;
            var r = new RingBlock { Entity = entity, Min = N(c, "min") ?? 0, Max = N(c, "max") ?? 100 };
            if (c.TryGetProperty("severity", out var sev) && sev.ValueKind == JsonValueKind.Object)
            {
                foreach (var p in sev.EnumerateObject())
                    if (p.Value.ValueKind == JsonValueKind.Number) r.Severity.Add((p.Value.GetDouble(), p.Name));
                r.Severity.Sort((a, b2) => a.From.CompareTo(b2.From));
            }
            var name = S(c, "name");
            if (name != null)
            {
                var parts = name.Split('|');
                if (parts[0].Contains('.') && !parts[0].Contains(' '))
                {
                    var ea = parts[0].Split('#');          // entity#attribute
                    r.SideEntity = ea[0];
                    if (ea.Length > 1) r.SideAttribute = ea[1];
                    if (parts.Length > 1) r.WordPos = parts[1];
                    if (parts.Length > 2) r.WordNeg = parts[2];
                    if (parts.Length > 3) r.WordZero = parts[3];
                }
                else r.Label = name;
            }
            return r;
        }

        static RingBlock ParseAodRing(JsonElement c)
        {
            var entity = S(c, "entity");
            if (entity == null) return null;
            var r = new RingBlock
            {
                Entity = entity, Min = N(c, "min") ?? 0, Max = N(c, "max") ?? 100, Severity = Thresholds(c),
                SideEntity = S(c, "side_entity"), SideAttribute = S(c, "side_attribute"), SideUnit = S(c, "side_unit"),
                SideDecimals = I(c, "side_decimals"), WordPos = S(c, "word_positive"), WordNeg = S(c, "word_negative"),
                WordZero = S(c, "word_zero"), Label = S(c, "label")
            };
            return r;
        }

        // thresholds: [{from, color}] (aod-* cards)
        static List<(double, string)> Thresholds(JsonElement c)
        {
            var list = new List<(double, string)>();
            if (!c.TryGetProperty("thresholds", out var th) || th.ValueKind != JsonValueKind.Array) return list;
            foreach (var t in th.EnumerateArray())
            {
                if (t.ValueKind != JsonValueKind.Object) continue;
                var from = N(t, "from");
                var col = S(t, "color");
                if (from != null && col != null) list.Add((from.Value, col));
            }
            list.Sort((a, b) => a.Item1.CompareTo(b.Item1));
            return list;
        }

        static BarsBlock ParseEntities(JsonElement c)
        {
            var b = new BarsBlock { Title = S(c, "title") };
            if (!c.TryGetProperty("entities", out var list) || list.ValueKind != JsonValueKind.Array) return null;
            foreach (var e in list.EnumerateArray())
            {
                string id = null, name = null;
                if (e.ValueKind == JsonValueKind.String) id = e.GetString();
                else if (e.ValueKind == JsonValueKind.Object)
                {
                    if (S(e, "type") == "divider") { b.Items.Add((null, null, null)); continue; }
                    id = S(e, "entity");
                    name = S(e, "name");
                }
                if (string.IsNullOrEmpty(id)) continue;
                // state_entity, or sensor.battery_level_x → sensor.battery_state_x, tells whether it is charging
                string st = e.ValueKind == JsonValueKind.Object ? S(e, "state_entity") : null;
                if (st == null && id.Contains("battery_level")) st = id.Replace("battery_level", "battery_state");
                b.Items.Add((id, name, st));
            }
            return b.Items.Count > 0 ? b : null;
        }

        static string AttributeFromStateContent(JsonElement c)
        {
            if (!c.TryGetProperty("state_content", out var sc)) return null;
            string v = null;
            if (sc.ValueKind == JsonValueKind.String) v = sc.GetString();
            else if (sc.ValueKind == JsonValueKind.Array && sc.GetArrayLength() > 0 && sc[0].ValueKind == JsonValueKind.String) v = sc[0].GetString();
            if (v == null || v == "state" || v == "name" || v == "last_changed" || v == "last_updated") return null;
            return v;
        }

        static string S(JsonElement e, string key) =>
            e.TryGetProperty(key, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() : null;

        static double? N(JsonElement e, string key) =>
            e.TryGetProperty(key, out var v) && v.ValueKind == JsonValueKind.Number ? v.GetDouble() : null;

        static int? I(JsonElement e, string key) =>
            e.TryGetProperty(key, out var v) && v.ValueKind == JsonValueKind.Number ? (int)v.GetDouble() : null;
    }

    // Reading values out of entity states
    public static class Values
    {
        public static string Text(Dictionary<string, EntityState> s, string id, string attribute = null)
        {
            if (id == null || !s.TryGetValue(id, out var e)) return null;
            if (attribute != null)
            {
                if (!e.Attr.TryGetValue(attribute, out var a)) return null;
                return a.ValueKind == JsonValueKind.String ? a.GetString() : a.ValueKind == JsonValueKind.Null ? null : a.ToString();
            }
            if (e.State == null || e.State == "unknown" || e.State == "unavailable") return null;
            return e.State;
        }

        public static double? Num(Dictionary<string, EntityState> s, string id, string attribute = null)
        {
            var t = Text(s, id, attribute);
            if (t == null) return null;
            return double.TryParse(t, NumberStyles.Float, CultureInfo.InvariantCulture, out var v) ? v : null;
        }

        public static string Unit(Dictionary<string, EntityState> s, string id)
        {
            if (id == null || !s.TryGetValue(id, out var e)) return null;
            if (e.Attr.TryGetValue("unit_of_measurement", out var u) && u.ValueKind == JsonValueKind.String) return u.GetString();
            if (e.Attr.TryGetValue("temperature_unit", out var tu) && tu.ValueKind == JsonValueKind.String) return tu.GetString();
            return null;
        }

        public static string FriendlyName(Dictionary<string, EntityState> s, string id)
        {
            if (id == null || !s.TryGetValue(id, out var e)) return id;
            return e.Attr.TryGetValue("friendly_name", out var n) && n.ValueKind == JsonValueKind.String ? n.GetString() : id;
        }

        // Number formatted for display: integers as is, otherwise one decimal; decimal comma in ru locale
        public static string Fmt(double v, int decimals = -1)
        {
            if (decimals < 0) decimals = Math.Abs(v) >= 100 || Math.Abs(v - Math.Round(v)) < 0.05 ? 0 : 1;
            var s = v.ToString("F" + decimals, CultureInfo.InvariantCulture);
            return CultureInfo.CurrentCulture.NumberFormat.NumberDecimalSeparator == "," ? s.Replace('.', ',') : s;
        }
    }
}
