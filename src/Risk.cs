using System;
using System.Collections;
using System.Collections.Generic;
using System.Drawing;
using static GptDegradeCheck.Lang;

namespace GptDegradeCheck
{
    /// <summary>One captured chat-requirements result.</summary>
    public sealed class PowResult
    {
        public DateTime Time = DateTime.Now;
        public string Url = "";
        public bool? Required;
        public string Difficulty;   // raw string, e.g. "0x0fffff" / "000032"
        public string Seed;
        public string Persona;      // e.g. chatgpt-paid / chatgpt-freeaccount
        public string Source = "";  // which target captured it
    }

    public enum RiskLevel { Unknown, VeryLow, Low, Medium, High }

    public static class Risk
    {
        /// <summary>
        /// Community rule of thumb: strip "0x" and leading zeros from difficulty,
        /// then look at how many hex digits remain. Fewer digits = harder PoW
        /// = the account/IP is treated as riskier (and more likely to get a weaker model).
        ///   >=5 digits: very low risk   (e.g. 0x0fffff, 0x20000)
        ///    4 digits : low risk        (e.g. 0x0fff .. 0x0032)
        ///    3 digits : medium risk     (e.g. 0x00031 .. 0x00004)
        ///   &lt;=2 digits: high risk       (e.g. 0x00003 .. 0x00000)
        /// </summary>
        public static RiskLevel Evaluate(string difficulty, out int significantDigits)
        {
            significantDigits = -1;
            if (string.IsNullOrWhiteSpace(difficulty)) return RiskLevel.Unknown;
            string d = difficulty.Trim().ToLowerInvariant();
            if (d.StartsWith("0x")) d = d.Substring(2);
            foreach (char c in d)
                if (!Uri.IsHexDigit(c)) return RiskLevel.Unknown;
            d = d.TrimStart('0');
            significantDigits = d.Length;
            if (d.Length >= 5) return RiskLevel.VeryLow;
            if (d.Length == 4) return RiskLevel.Low;
            if (d.Length == 3) return RiskLevel.Medium;
            return RiskLevel.High;
        }

        public static string Describe(RiskLevel r)
        {
            switch (r)
            {
                case RiskLevel.VeryLow: return T("Very low risk: normal, not degraded", "极低风险：正常，未降智");
                case RiskLevel.Low: return T("Low risk: mostly normal, keep an eye on it", "低风险：基本正常，建议继续观察");
                case RiskLevel.Medium: return T("Medium risk: possibly degraded", "中风险：可能已被降智");
                case RiskLevel.High: return T("High risk: likely degraded (try another IP / node)", "高风险：大概率已被降智（建议更换 IP / 节点）");
                default: return T("Unknown", "未知");
            }
        }

        /// <summary>Short level name: the part of Describe() before the colon.</summary>
        public static string Name(RiskLevel r) => Describe(r).Split(':', '：')[0];

        public static Color ColorOf(RiskLevel r)
        {
            switch (r)
            {
                case RiskLevel.VeryLow: return Color.FromArgb(22, 150, 70);
                case RiskLevel.Low: return Color.FromArgb(120, 160, 30);
                case RiskLevel.Medium: return Color.FromArgb(230, 130, 0);
                case RiskLevel.High: return Color.FromArgb(210, 40, 40);
                default: return Color.DimGray;
            }
        }

        /// <summary>Search a parsed JSON tree for a "proofofwork" object (location differs between API versions).</summary>
        public static PowResult Extract(object json, string url)
        {
            var res = new PowResult { Url = url ?? "" };
            bool found = false;
            Walk(json, res, ref found, 0);
            return found ? res : null;
        }

        static void Walk(object node, PowResult res, ref bool found, int depth)
        {
            if (node == null || depth > 12) return;
            if (node is IDictionary<string, object> dict)
            {
                foreach (var kv in dict)
                {
                    string k = kv.Key.ToLowerInvariant();
                    if ((k == "proofofwork" || k == "proof_of_work" || k == "pow") && kv.Value is IDictionary<string, object> pow)
                    {
                        found = true;
                        if (pow.TryGetValue("required", out var req) && req is bool b) res.Required = b;
                        if (pow.TryGetValue("difficulty", out var dif) && dif != null) res.Difficulty = dif.ToString();
                        if (pow.TryGetValue("seed", out var seed) && seed != null) res.Seed = seed.ToString();
                    }
                    else if (k == "persona" && kv.Value is string p)
                    {
                        res.Persona = p;
                    }
                    else
                    {
                        Walk(kv.Value, res, ref found, depth + 1);
                    }
                }
            }
            else if (node is IEnumerable list && !(node is string))
            {
                foreach (var item in list) Walk(item, res, ref found, depth + 1);
            }
        }
    }
}
