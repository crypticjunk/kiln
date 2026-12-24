// SPDX-License-Identifier: MIT
// Per-file "when" / "unless" condition evaluation for skills/*.json in managed Kiln.Skills (1.0, kiln#389).
// Matches native/services/skills/file_conditions.h so "trees" and "gameTree" files follow the exact same rules.
using System.Globalization;
using System.Text.Json.Nodes;

namespace Kiln;

internal static class SkillsFileConditions
{
    internal readonly record struct EvalResult(bool Valid, bool Matched, bool HadConditions, string Summary);

    private static readonly HashSet<string> KnownLoaders = new(StringComparer.OrdinalIgnoreCase)
    {
        "kiln", "native", "plugin", "emf", "eml", "shroudforge", "set",
        "greeneye", "flame", "shroudtopia", "enshwick", "shroudlink", "ember", "dllmod",
    };

    private static readonly HashSet<string> KnownFields = new(StringComparer.Ordinal)
    {
        "mod", "loader", "engine", "version", "installed", "side",
        "shroudforgeMod", "kilnMod", "emlMod", "emfMod", "nativeMod",
    };

    private sealed record Clause(string? ModId, string? Loader, string? VersionRaw, bool InstalledOnly, string? Side);

    internal static EvalResult Evaluate(JsonObject doc, IReadOnlyList<KnownModInfo> knownMods, ModSide processSide)
    {
        var whenClauses = new List<Clause>();
        var unlessClauses = new List<Clause>();
        if (!ParseList(doc, "when", whenClauses, out var err) || !ParseList(doc, "unless", unlessClauses, out err))
            return new EvalResult(false, false, true, err!);
        var had = whenClauses.Count > 0 || unlessClauses.Count > 0;
        if (!had) return new EvalResult(true, true, false, "");

        var met = new List<string>();
        foreach (var c in whenClauses)
        {
            if (!EvalClause(c, knownMods, processSide, out var detail))
                return new EvalResult(true, false, true, "when not met: " + detail);
            met.Add(detail);
        }
        foreach (var c in unlessClauses)
        {
            if (EvalClause(c, knownMods, processSide, out var detail))
                return new EvalResult(true, false, true, "unless matched: " + detail);
            met.Add($"not ({Describe(c)})");
        }
        return new EvalResult(true, true, true, string.Join("; ", met));
    }

    private static string Describe(Clause c)
    {
        var parts = new List<string>();
        if (!string.IsNullOrEmpty(c.ModId))
        {
            var s = (string.IsNullOrEmpty(c.Loader) ? "" : c.Loader + ":") + c.ModId;
            if (!string.IsNullOrEmpty(c.VersionRaw)) s += " " + c.VersionRaw;
            if (c.InstalledOnly) s += " (installed)";
            parts.Add(s);
        }
        if (!string.IsNullOrEmpty(c.Side)) parts.Add("side=" + c.Side);
        return string.Join(", ", parts);
    }

    private static bool ParseList(JsonObject doc, string key, List<Clause> output, out string? error)
    {
        error = null;
        if (!doc.TryGetPropertyValue(key, out var node) || node is null) return true;
        if (node is JsonObject obj)
        {
            if (!ParseClause(obj, out var c, out var err)) { error = $"{key}: {err}"; return false; }
            output.Add(c!);
            return true;
        }
        if (node is JsonArray arr)
        {
            for (var i = 0; i < arr.Count; i++)
            {
                if (arr[i] is not JsonObject item) { error = $"{key}[{i}]: condition entry must be a JSON object"; return false; }
                if (!ParseClause(item, out var c, out var err)) { error = $"{key}[{i}]: {err}"; return false; }
                output.Add(c!);
            }
            return true;
        }
        error = $"\"{key}\" must be a condition object or an array of condition objects";
        return false;
    }

    private static bool ParseClause(JsonObject obj, out Clause? clause, out string? error)
    {
        clause = null;
        error = null;
        foreach (var (k, _) in obj)
            if (!KnownFields.Contains(k)) { error = $"unknown condition field \"{k}\""; return false; }

        string? modId = null;
        string? loader = null;

        bool TakeShorthand(string field, string loaderName, out string? err)
        {
            err = null;
            if (!obj.TryGetPropertyValue(field, out var n)) return true;
            if (n is not JsonValue v || !v.TryGetValue<string>(out var s) || string.IsNullOrEmpty(s))
            {
                err = $"\"{field}\" must be a non-empty mod id string";
                return false;
            }
            if (modId is not null) { err = "condition names more than one mod key"; return false; }
            loader = loaderName;
            modId = s;
            return true;
        }

        if (obj.TryGetPropertyValue("mod", out var modNode))
        {
            if (modNode is not JsonValue v || !v.TryGetValue<string>(out var raw) || string.IsNullOrEmpty(raw))
            {
                error = "\"mod\" must be a non-empty string";
                return false;
            }
            var colon = raw.IndexOf(':');
            if (colon > 0 && colon + 1 < raw.Length && KnownLoaders.Contains(raw[..colon]))
            {
                loader = raw[..colon].ToLowerInvariant();
                modId = raw[(colon + 1)..];
            }
            else modId = raw;
        }
        if (!TakeShorthand("shroudforgeMod", "shroudforge", out error)) return false;
        if (!TakeShorthand("kilnMod", "kiln", out error)) return false;
        if (!TakeShorthand("emlMod", "eml", out error)) return false;
        if (!TakeShorthand("emfMod", "emf", out error)) return false;
        if (!TakeShorthand("nativeMod", "native", out error)) return false;

        foreach (var lf in new[] { "loader", "engine" })
        {
            if (!obj.TryGetPropertyValue(lf, out var ln)) continue;
            if (ln is not JsonValue v || !v.TryGetValue<string>(out var s) || string.IsNullOrEmpty(s))
            {
                error = $"\"{lf}\" must be a non-empty loader name";
                return false;
            }
            var low = s.ToLowerInvariant();
            if (!KnownLoaders.Contains(low)) { error = $"unknown loader \"{low}\""; return false; }
            if (loader is not null && !string.Equals(loader, low, StringComparison.OrdinalIgnoreCase))
            {
                error = $"conflicting loaders \"{loader}\" and \"{low}\"";
                return false;
            }
            loader = low;
        }

        string? versionRaw = null;
        if (obj.TryGetPropertyValue("version", out var vn))
        {
            if (vn is not JsonValue v || !v.TryGetValue<string>(out var s) || string.IsNullOrEmpty(s))
            {
                error = "\"version\" must be a non-empty version range string";
                return false;
            }
            if (!TryParseRange(s, out _, out var rerr))
            {
                error = $"invalid version range \"{s}\": {rerr}";
                return false;
            }
            versionRaw = s;
        }

        var installedOnly = false;
        if (obj.TryGetPropertyValue("installed", out var ins))
        {
            if (ins is not JsonValue v || !v.TryGetValue<bool>(out var b))
            {
                error = "\"installed\" must be true or false";
                return false;
            }
            installedOnly = b;
        }

        string? side = null;
        if (obj.TryGetPropertyValue("side", out var sn))
        {
            if (sn is not JsonValue v || !v.TryGetValue<string>(out var s))
            {
                error = "\"side\" must be \"client\" or \"server\"";
                return false;
            }
            side = s.ToLowerInvariant();
            if (side is not ("client" or "server")) { error = "\"side\" must be \"client\" or \"server\""; return false; }
        }

        if (modId is null && side is null)
        {
            error = "condition must specify a mod (\"mod\", \"shroudforgeMod\", ...) or \"side\"";
            return false;
        }
        if (modId is null && (loader is not null || versionRaw is not null || installedOnly))
        {
            error = "\"loader\", \"version\", and \"installed\" require a mod id";
            return false;
        }
        clause = new Clause(modId, loader, versionRaw, installedOnly, side);
        return true;
    }

    private static bool EvalClause(Clause c, IReadOnlyList<KnownModInfo> mods, ModSide processSide, out string detail)
    {
        var isServer = processSide != ModSide.Client;
        if (c.Side is not null)
        {
            var wantServer = c.Side == "server";
            if (wantServer != isServer)
            {
                detail = $"side is {(isServer ? "server" : "client")}, expected {c.Side}";
                return false;
            }
        }
        if (c.ModId is null)
        {
            detail = "side=" + c.Side;
            return true;
        }
        TryParseRange(c.VersionRaw ?? "*", out var range, out _);

        KnownModInfo? bestInstalled = null;
        KnownModInfo? bestEnabled = null;
        foreach (var m in mods)
        {
            if (c.Loader is not null)
            {
                var loaderMatch = string.Equals(m.LoaderName, c.Loader, StringComparison.OrdinalIgnoreCase) ||
                                  string.Equals(ModLoaderNames.NameOf(m.Loader), c.Loader, StringComparison.OrdinalIgnoreCase);
                if (!loaderMatch) continue;
            }
            if (!ModLoaderNames.MatchesId(m, c.ModId)) continue;
            if (m.IsInstalled && bestInstalled is null) bestInstalled = m;
            if (m.IsInstalled && m.IsEnabled)
            {
                if (c.VersionRaw is null || (TryParseVersion(m.Version, out var mv) && MatchesRange(range, mv)))
                {
                    bestEnabled = m;
                    break;
                }
                bestEnabled ??= m;
            }
        }

        var target = (string.IsNullOrEmpty(c.Loader) ? "" : c.Loader + ":") + c.ModId;
        var chosen = c.InstalledOnly ? (bestEnabled ?? bestInstalled) : bestEnabled;
        if (chosen is null)
        {
            detail = !c.InstalledOnly && bestInstalled is not null
                ? $"{target} is installed ({(string.IsNullOrEmpty(bestInstalled.Version) ? "no version" : bestInstalled.Version)}) but not enabled"
                : $"{target} is not {(c.InstalledOnly ? "installed" : "enabled")}";
            return false;
        }
        if (c.VersionRaw is not null)
        {
            if (string.IsNullOrEmpty(chosen.Version) || !TryParseVersion(chosen.Version, out var mv))
            {
                detail = $"{target} has version \"{chosen.Version}\", which does not match {c.VersionRaw}";
                return false;
            }
            if (!MatchesRange(range, mv))
            {
                detail = $"{target} is version {chosen.Version}, does not match {c.VersionRaw}";
                return false;
            }
        }
        var ln = string.IsNullOrEmpty(chosen.LoaderName) ? ModLoaderNames.NameOf(chosen.Loader) : chosen.LoaderName;
        var ver = string.IsNullOrEmpty(chosen.Version) ? "" : " " + chosen.Version;
        detail = $"{ln}:{chosen.Id}{ver} {(chosen.IsEnabled ? "is enabled" : "is installed")}";
        return true;
    }

    // ---- Lightweight SemVer + range matcher matching Kiln's manifest grammar ----
    private readonly record struct SemVer(int Major, int Minor, int Patch, string[] Pre) : IComparable<SemVer>
    {
        public int CompareTo(SemVer o)
        {
            var c = Major.CompareTo(o.Major);
            if (c != 0) return c;
            c = Minor.CompareTo(o.Minor);
            if (c != 0) return c;
            c = Patch.CompareTo(o.Patch);
            if (c != 0) return c;
            if (Pre.Length == 0 && o.Pre.Length == 0) return 0;
            if (Pre.Length == 0) return 1;
            if (o.Pre.Length == 0) return -1;
            for (var i = 0; i < Math.Min(Pre.Length, o.Pre.Length); i++)
            {
                var an = long.TryParse(Pre[i], NumberStyles.None, CultureInfo.InvariantCulture, out var ai);
                var bn = long.TryParse(o.Pre[i], NumberStyles.None, CultureInfo.InvariantCulture, out var bi);
                c = an && bn ? ai.CompareTo(bi) : an ? -1 : bn ? 1 : string.CompareOrdinal(Pre[i], o.Pre[i]);
                if (c != 0) return c;
            }
            return Pre.Length.CompareTo(o.Pre.Length);
        }
    }

    private readonly record struct Comparator(string Op, SemVer V);

    private static bool TryParseVersion(string text, out SemVer v)
    {
        v = default;
        if (!TryParsePartial(text, out var parts, out var count, out var pre, out var wild) || count == 0 || wild) return false;
        v = new SemVer(parts[0], count > 1 ? parts[1] : 0, count > 2 ? parts[2] : 0, pre);
        return true;
    }

    private static bool TryParsePartial(string text, out int[] parts, out int count, out string[] pre, out bool wild)
    {
        parts = [0, 0, 0];
        count = 0;
        pre = [];
        wild = false;
        var s = text.Trim();
        if (s.Length == 0) return false;
        if (s[0] is 'v' or 'V') s = s[1..];
        var plus = s.IndexOf('+');
        if (plus >= 0) s = s[..plus];
        var dash = s.IndexOf('-');
        if (dash >= 0)
        {
            pre = s[(dash + 1)..].Split('.');
            if (pre.Any(string.IsNullOrEmpty)) return false;
            s = s[..dash];
        }
        var segs = s.Split('.');
        if (segs.Length is 0 or > 3) return false;
        for (var i = 0; i < segs.Length; i++)
        {
            if (segs[i] is "x" or "X" or "*") { wild = true; continue; }
            if (wild) return false;
            if (!int.TryParse(segs[i], NumberStyles.None, CultureInfo.InvariantCulture, out parts[i])) return false;
            count = i + 1;
        }
        return !(wild && pre.Length > 0);
    }

    private static bool TryParseRange(string text, out List<List<Comparator>> sets, out string error)
    {
        sets = [];
        error = "";
        var trimmed = text.Trim();
        if (trimmed.Length == 0 || trimmed == "*") { sets.Add([]); return true; }
        foreach (var rawOr in trimmed.Split("||"))
        {
            var set = new List<Comparator>();
            var tokens = rawOr.Trim().Split([' ', '\t', ','], StringSplitOptions.RemoveEmptyEntries);
            if (tokens.Length == 0) { error = "empty range clause"; return false; }
            foreach (var tok in tokens)
            {
                if (tok == "*") continue;
                string op;
                string rest;
                if (tok.StartsWith(">=", StringComparison.Ordinal) || tok.StartsWith("<=", StringComparison.Ordinal))
                { op = tok[..2]; rest = tok[2..]; }
                else if (tok[0] is '>' or '<' or '=' or '^' or '~')
                { op = tok[..1]; rest = tok[1..]; }
                else { op = "="; rest = tok; }
                if (!TryParsePartial(rest, out var p, out var count, out var pre, out var wild) || (count == 0 && !wild))
                { error = $"invalid version \"{tok}\""; return false; }
                var v = new SemVer(p[0], count > 1 ? p[1] : 0, count > 2 ? p[2] : 0, pre);
                switch (op)
                {
                    case "^":
                        set.Add(new(">=", v));
                        set.Add(new("<", p[0] > 0 ? new SemVer(p[0] + 1, 0, 0, [])
                            : p[1] > 0 ? new SemVer(0, p[1] + 1, 0, [])
                            : new SemVer(0, 0, p[2] + 1, [])));
                        break;
                    case "~":
                        set.Add(new(">=", v));
                        set.Add(new("<", count == 1 ? new SemVer(p[0] + 1, 0, 0, []) : new SemVer(p[0], p[1] + 1, 0, [])));
                        break;
                    case "=" when wild || count < 3:
                        set.Add(new(">=", v));
                        set.Add(new("<", count == 1 ? new SemVer(p[0] + 1, 0, 0, []) : new SemVer(p[0], p[1] + 1, 0, [])));
                        break;
                    default:
                        set.Add(new(op, v));
                        break;
                }
            }
            sets.Add(set);
        }
        return true;
    }

    private static bool MatchesRange(List<List<Comparator>> sets, SemVer v)
    {
        foreach (var set in sets)
        {
            var ok = true;
            foreach (var c in set)
            {
                var cmp = v.CompareTo(c.V);
                ok &= c.Op switch
                {
                    ">=" => cmp >= 0,
                    "<=" => cmp <= 0,
                    ">" => cmp > 0,
                    "<" => cmp < 0,
                    _ => cmp == 0,
                };
                if (!ok) break;
            }
            if (ok) return true;
        }
        return false;
    }
}
