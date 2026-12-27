using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using PEMS.Application.Definitions;

namespace PEMS.Web.Definitions;

/// <summary>The index of the actions the written screens offer.</summary>
public sealed partial class DerivedModelStore
{
    /// <summary>
    /// what <c>OfferedAsync</c> reads from the written screens, pages and forms, built once per definitions signature (each one's kind, key, hash and size, as
    /// <see cref="ActionConventions"/> keys its index), so a publish rebuilds it:
    /// <list type="bullet">
    /// <item><c>Own</c>: the models <c>m.x</c> with a screen <c>m.x.s</c> of their own; <c>Lists</c>: their list screens (purpose <c>list</c>) with the
    /// arrangement, in screen order; <c>Faults</c>: a model whose screen could not be read (the lookup fails for that model only, as before);</item>
    /// <item><c>Named</c>: every key a screen, page or form names as <c>/a/{key}</c> or <c>"actionKey": "{key}"</c>; <c>Exports</c>: every address <c>/m/x</c>
    /// named as <c>/api/m/x/export</c>.</item>
    /// </list>
    /// The patterns are built once and match where the per-model patterns did (a key ends at the first character that is not <c>[a-z0-9._-]</c>; each
    /// occurrence is read, overlapping ones too).
    /// </summary>
    internal sealed record OfferIndex(
        string Signature,
        IReadOnlySet<string> Own,
        IReadOnlyDictionary<string, List<(string Key, ScreenArrangement Arrangement)>> Lists,
        IReadOnlyDictionary<string, Exception> Faults,
        IReadOnlySet<string> Named,
        IReadOnlySet<string> Exports)
    {
        private static readonly Regex ActionAddress = new(@"(?<=/a/)[a-z0-9._-]+", RegexOptions.Compiled | RegexOptions.CultureInvariant);
        private static readonly Regex ActionKey = new("(?<=\"actionKey\"\\s*:\\s*\")[^\"]*(?=\")", RegexOptions.Compiled | RegexOptions.CultureInvariant);
        private static readonly Regex ExportAddress = new(@"/api(?=(?<address>/[a-z0-9_-]+/[a-z0-9_-]+)/export(?![a-z0-9._-]))",
            RegexOptions.Compiled | RegexOptions.CultureInvariant);

        public static OfferIndex Build(string signature, IReadOnlyList<PublishedDefinition> screens, IReadOnlyList<PublishedDefinition> pages,
            IReadOnlyList<PublishedDefinition> forms)
        {
            var own = new HashSet<string>(StringComparer.Ordinal);
            var lists = new Dictionary<string, List<(string Key, ScreenArrangement Arrangement)>>(StringComparer.Ordinal);
            var faults = new Dictionary<string, Exception>(StringComparer.Ordinal);
            foreach (var s in screens)
            {
                // the screen m.x.s belongs to the model m.x: its key up to the last dot
                var dot = s.Key.LastIndexOf('.');
                if (dot < 0) continue;
                var modelKey = s.Key[..dot];
                own.Add(modelKey);
                if (faults.ContainsKey(modelKey)) continue;
                try
                {
                    if (PayloadOf(s) is not { } payload || Str(payload["purpose"]) != "list") continue;
                    if (!lists.TryGetValue(modelKey, out var of)) lists[modelKey] = of = [];
                    of.Add((s.Key, ScreenArrangement.From(payload)));
                }
                catch (Exception e) { faults[modelKey] = e; }
            }

            var named = new HashSet<string>(StringComparer.Ordinal);
            var exports = new HashSet<string>(StringComparer.Ordinal);
            foreach (var d in screens.Concat(pages).Concat(forms))
            {
                var json = d.PayloadJson;
                if (json.Contains("/a/", StringComparison.Ordinal))
                    foreach (Match m in ActionAddress.Matches(json)) named.Add(m.Value);
                if (json.Contains("\"actionKey\"", StringComparison.Ordinal))
                    foreach (Match m in ActionKey.Matches(json)) named.Add(m.Value);
                if (json.Contains("/api/", StringComparison.Ordinal))
                    foreach (Match m in ExportAddress.Matches(json)) exports.Add(m.Groups["address"].Value);
            }
            return new OfferIndex(signature, own, lists, faults, named, exports);
        }

        public static string SignatureOf(string appKey, IReadOnlyList<PublishedDefinition> screens, IReadOnlyList<PublishedDefinition> pages,
            IReadOnlyList<PublishedDefinition> forms)
        {
            var sb = new StringBuilder(appKey);
            foreach (var list in new[] { screens, pages, forms })
            {
                sb.Append('|');
                foreach (var d in list.OrderBy(d => d.Key, StringComparer.Ordinal))
                    sb.Append(d.Key).Append(':').Append(d.ContentHash).Append(':').Append(d.PayloadJson.Length.ToString(CultureInfo.InvariantCulture))
                        .Append(';');
            }
            return ModelInfo.HashOf(sb.ToString());
        }
    }

    /// <summary>
    /// the last <see cref="OfferIndex"/> and its signature. The process shares one (<see cref="Shared"/>); a test may give its own and read
    /// <see cref="Builds"/>.
    /// </summary>
    public sealed class OfferCache
    {
        internal static readonly OfferCache Shared = new();
        private volatile OfferIndex? _index;
        private int _builds;

        /// <summary>How many times the index was built: once per signature while the definitions stay as they are.</summary>
        public int Builds => Volatile.Read(ref _builds);

        internal OfferIndex Get(string signature, Func<OfferIndex> build)
        {
            var index = _index;
            if (index is not null && index.Signature == signature) return index;
            Interlocked.Increment(ref _builds);
            index = build();
            _index = index;
            return index;
        }
    }
}
