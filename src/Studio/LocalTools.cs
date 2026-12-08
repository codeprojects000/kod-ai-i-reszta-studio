using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;

namespace KaiLocal
{
    internal sealed class LocalTools
    {
        private readonly string document;
        private readonly Action<string> log;
        public readonly List<string> Trace = new List<string>();

        public LocalTools(string document, Action<string> log)
        {
            this.document = document;
            this.log = log;
        }

        public object[] Definitions()
        {
            var tools = new List<object> { Definition("calculate", "Oblicz działanie arytmetyczne (+, -, *, /, nawiasy). Używaj kropki dziesiętnej.", "expression") };
            if (!string.IsNullOrEmpty(document))
                tools.Add(Definition("find_in_attachment", "Znajdź wiersze z podanym wyrażeniem w załączonym tekście.", "query"));
            return tools.ToArray();
        }

        private static object Definition(string name, string description, string argument)
        {
            return new
            {
                type = "function",
                function = new
                {
                    name, description,
                    parameters = new { type = "object", properties = new Dictionary<string, object> { { argument, new { type = "string" } } },
                        required = new[] { argument } }
                }
            };
        }

        public string Execute(ToolCall call)
        {
            var function = call == null ? null : call.function;
            string name = function == null ? "" : function.name ?? "";
            string input = "";
            string result;
            try
            {
                switch (name)
                {
                    case "calculate":
                        input = Argument(function, "expression");
                        result = Arithmetic.Calculate(input).ToString("G29", CultureInfo.InvariantCulture);
                        break;
                    case "find_in_attachment":
                        input = Argument(function, "query").Trim();
                        result = Find(input);
                        break;
                    default: result = "Narzędzie jest niedostępne."; break;
                }
            }
            catch (FormatException) { result = "Nieprawidłowe wyrażenie lub argument."; }
            catch (ArithmeticException) { result = "Błąd działania: dzielenie przez zero lub przekroczony zakres."; }
            string entry = (name == "calculate" ? "Kalkulator" : name == "find_in_attachment" ? "Szukaj w załączniku" : "Narzędzie niedostępne") +
                " · " + (input.Length > 120 ? input.Substring(0, 120) : input) + " → " + result;
            Trace.Add(entry);
            log(entry);
            return result;
        }

        private static string Argument(ToolFunction call, string key)
        {
            object value;
            if (call.arguments == null || !call.arguments.TryGetValue(key, out value) || !(value is string))
                throw new FormatException();
            return (string)value;
        }

        private string Find(string query)
        {
            if (string.IsNullOrEmpty(document)) return "Brak tekstowego załącznika.";
            if (query.Length < 2 || query.Length > 120 || query.IndexOf('\n') >= 0) throw new FormatException();
            string[] lines = document.Replace("\r\n", "\n").Replace('\r', '\n').Split('\n');
            var found = new List<string>();
            for (int i = 0; i < lines.Length && found.Count < 4; i++)
            {
                string line = lines[i];
                int at = line.IndexOf(query, StringComparison.OrdinalIgnoreCase);
                if (at < 0) continue;
                int start = Math.Max(0, at - 90);
                found.Add((i + 1) + ": " + (start > 0 ? "…" : "") +
                    line.Substring(start, Math.Min(260, line.Length - start)) + (line.Length - start > 260 ? "…" : ""));
            }
            return found.Count == 0 ? "Brak dopasowań." : string.Join("\n", found);
        }
    }

    internal sealed class Arithmetic
    {
        private readonly string text;
        private int index;
        private Arithmetic(string text) { this.text = text; }

        public static decimal Calculate(string text)
        {
            if (string.IsNullOrWhiteSpace(text) || text.Length > 180) throw new FormatException();
            var expression = new Arithmetic(text.Replace(',', '.'));
            decimal result = expression.Sum();
            expression.Space();
            if (expression.index != expression.text.Length) throw new FormatException();
            return result;
        }

        private void Space()
        {
            while (index < text.Length && char.IsWhiteSpace(text[index])) index++;
        }

        private bool Take(char character)
        {
            Space();
            if (index >= text.Length || text[index] != character) return false;
            index++;
            return true;
        }

        private decimal Sum()
        {
            decimal value = Product();
            for (;;)
            {
                if (Take('+')) value += Product();
                else if (Take('-')) value -= Product();
                else return value;
            }
        }

        private decimal Product()
        {
            decimal value = Factor();
            for (;;)
            {
                if (Take('*')) value *= Factor();
                else if (Take('/')) value /= Factor();
                else return value;
            }
        }

        private decimal Factor()
        {
            if (Take('-')) return -Factor();
            if (Take('+')) return Factor();
            if (Take('('))
            {
                decimal value = Sum();
                if (!Take(')')) throw new FormatException();
                return value;
            }
            int begin = index;
            while (index < text.Length && ((text[index] >= '0' && text[index] <= '9') || text[index] == '.')) index++;
            decimal result;
            if (!decimal.TryParse(text.Substring(begin, index - begin), NumberStyles.AllowDecimalPoint,
                CultureInfo.InvariantCulture, out result)) throw new FormatException();
            return result;
        }
    }
}
