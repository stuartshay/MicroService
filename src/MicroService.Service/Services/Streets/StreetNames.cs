using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text.RegularExpressions;

namespace MicroService.Service.Services.Streets
{
    /// <summary>
    /// Street names as the city's Street Centerline (CSCL) writes them: upper case, numbered streets in
    /// figures and street types abbreviated, e.g. "5 AVE", "PARK AVE S". CSCL is not consistent about
    /// directions ("WEST ST" and "EAST RIVER LN", but "W  42 ST" and "E  BROADWAY" with two spaces), so a
    /// name is looked up by each of its <see cref="Spellings"/>.
    /// </summary>
    public static partial class StreetNames
    {
        /// <summary>
        /// The longest name a request takes.
        /// </summary>
        public const int MaxLength = 64;

        private static readonly Dictionary<string, string> Words = new(StringComparer.OrdinalIgnoreCase)
        {
            ["FIRST"] = "1", ["SECOND"] = "2", ["THIRD"] = "3", ["FOURTH"] = "4", ["FIFTH"] = "5",
            ["SIXTH"] = "6", ["SEVENTH"] = "7", ["EIGHTH"] = "8", ["NINTH"] = "9", ["TENTH"] = "10",
            ["ELEVENTH"] = "11", ["TWELFTH"] = "12",
            ["AVENUE"] = "AVE", ["AV"] = "AVE", ["STREET"] = "ST", ["PLACE"] = "PL", ["BOULEVARD"] = "BLVD",
            ["ROAD"] = "RD", ["DRIVE"] = "DR", ["PARKWAY"] = "PKWY", ["LANE"] = "LN", ["TERRACE"] = "TER",
            ["COURT"] = "CT", ["SQUARE"] = "SQ",
        };

        private static readonly Dictionary<string, string> Directions = new(StringComparer.Ordinal)
        {
            ["EAST"] = "E", ["WEST"] = "W", ["NORTH"] = "N", ["SOUTH"] = "S",
            ["E"] = "EAST", ["W"] = "WEST", ["N"] = "NORTH", ["S"] = "SOUTH",
        };

        private static readonly string[] Ordinals =
            ["First", "Second", "Third", "Fourth", "Fifth", "Sixth", "Seventh", "Eighth", "Ninth", "Tenth", "Eleventh", "Twelfth"];

        /// <summary>
        /// CSCL's street types, written out.
        /// </summary>
        private static readonly Dictionary<string, string> Types = new(StringComparer.Ordinal)
        {
            ["AVE"] = "Avenue", ["ST"] = "Street", ["PL"] = "Place", ["BLVD"] = "Boulevard", ["RD"] = "Road",
            ["DR"] = "Drive", ["PKWY"] = "Parkway", ["LN"] = "Lane", ["TER"] = "Terrace", ["CT"] = "Court",
            ["SQ"] = "Square", ["PLZ"] = "Plaza", ["CIR"] = "Circle", ["CRES"] = "Crescent", ["EXPY"] = "Expressway",
            ["HWY"] = "Highway", ["ALY"] = "Alley", ["GRN"] = "Green", ["HTS"] = "Heights", ["TPKE"] = "Turnpike",
            ["GDNS"] = "Gardens", ["ESPL"] = "Esplanade", ["PROM"] = "Promenade", ["BDWK"] = "Boardwalk",
        };

        /// <summary>
        /// A name in CSCL style, single-spaced: "Fifth Avenue" and "5th Ave" are both "5 AVE"; "W. 42nd Street"
        /// is "W 42 ST". Directions are left as written; <see cref="Spellings"/> tries the other forms.
        /// </summary>
        public static string Normalize(string name)
        {
            ArgumentNullException.ThrowIfNull(name);
            var words = WordPattern().Matches(name.Replace('.', ' ')).Select(m => Word(m.Value));
            return string.Join(' ', words).ToUpperInvariant();
        }

        /// <summary>
        /// The spellings to look a normalized name up by, the name itself first: a leading direction as the
        /// word and as its letter padded with two spaces ("WEST 42 ST", "W  42 ST"), and a trailing direction
        /// after two or more words as the letter and as the word ("PARK AVE S", "PARK AVE SOUTH").
        /// </summary>
        public static IReadOnlyList<string> Spellings(string normalized)
        {
            ArgumentNullException.ThrowIfNull(normalized);
            var words = normalized.Split(' ', StringSplitOptions.RemoveEmptyEntries);
            if (words.Length < 2)
            {
                return [string.Join(' ', words)];
            }

            var first = Choices(words[0], leading: true);
            var last = words.Length >= 3 ? Choices(words[^1], leading: false) : [words[^1]];
            var middle = string.Join(' ', words[1..^1]);
            var spellings = Combine(first, middle, last);

            // The name as written comes first, single-spaced
            var written = string.Join(' ', words);
            var index = spellings.FindIndex(s => Collapse(s) == written);
            if (index > 0)
            {
                var spelling = spellings[index];
                spellings.RemoveAt(index);
                spellings.Insert(0, spelling);
            }

            return spellings;
        }

        /// <summary>
        /// Every first word with every last word around the middle, each spelling once.
        /// </summary>
        private static List<string> Combine(string[] first, string middle, string[] last)
        {
            var spellings = new List<string>();
            foreach (var start in first)
            {
                foreach (var end in last)
                {
                    // A one-letter leading direction is padded to two characters
                    var separator = start.Length == 1 && Directions.ContainsKey(start) ? "  " : " ";
                    var rest = middle.Length == 0 ? end : middle + " " + end;
                    var spelling = start + separator + rest;
                    if (!spellings.Contains(spelling, StringComparer.Ordinal))
                    {
                        spellings.Add(spelling);
                    }
                }
            }

            return spellings;
        }

        /// <summary>
        /// A CSCL name single-spaced, as the API shows it ("W  42 ST" is "W 42 ST").
        /// </summary>
        public static string Collapse(string name) =>
            string.Join(' ', (name ?? string.Empty).Split(' ', StringSplitOptions.RemoveEmptyEntries));

        /// <summary>
        /// A CSCL name as people write it: "5 AVE" is "Fifth Avenue" and "W  42 ST" is "West 42nd Street".
        /// </summary>
        public static string Display(string name)
        {
            var words = Collapse(name).ToUpperInvariant().Split(' ', StringSplitOptions.RemoveEmptyEntries);
            var display = string.Join(' ', words.Select((_, i) => DisplayWord(words, i)));

            // "MC KINLEY AVE" is McKinley Avenue
            return display.Replace("Mc ", "Mc", StringComparison.Ordinal);
        }

        /// <summary>
        /// True for a name the requests take: letters, figures, spaces, apostrophes and hyphens, at most <see cref="MaxLength"/> characters.
        /// </summary>
        public static bool IsValid(string name) =>
            !string.IsNullOrWhiteSpace(name) && name.Length <= MaxLength && AllowedPattern().IsMatch(name);

        private static string DisplayWord(string[] words, int index) =>
            DisplayDirection(words, index) ?? DisplayNumber(words, index) ?? (EndsName(words, index) ? DisplayType(words[index]) : words[index] switch
            {
                "ST" => "St.",
                "DR" => "Dr.",
                "OF" or "THE" when index > 0 => words[index].ToLowerInvariant(),
                _ => DisplayType(words[index]),
            });

        /// <summary>
        /// A one-letter direction that starts the name or, after two or more words, ends it; AVE S is Avenue S.
        /// </summary>
        private static string? DisplayDirection(string[] words, int index)
        {
            var starts = index == 0 && words.Length > 1;
            var ends = index == words.Length - 1 && words.Length >= 3;
            return (starts || ends) && words[index].Length == 1 && Directions.TryGetValue(words[index], out var direction)
                ? Capitalize(direction)
                : null;
        }

        /// <summary>
        /// The number of a numbered street: Fifth Avenue, but 13th Avenue and 5th Street.
        /// </summary>
        private static string? DisplayNumber(string[] words, int index)
        {
            if (index == words.Length - 1 || !Types.ContainsKey(words[index + 1])
                || !int.TryParse(words[index], NumberStyles.None, CultureInfo.InvariantCulture, out var number))
            {
                return null;
            }

            return words[index + 1] == "AVE" && number is > 0 and <= 12 ? Ordinals[number - 1] : Ordinal(number);
        }

        /// <summary>
        /// True for the word that ends the name, a direction aside: there ST is Street and DR is Drive,
        /// and elsewhere they are Saint and Doctor (ST NICHOLAS AVE, AVE ST JOHN).
        /// </summary>
        private static bool EndsName(string[] words, int index) =>
            index > 0 && (index == words.Length - 1 || (index == words.Length - 2 && Directions.ContainsKey(words[^1])));

        private static string DisplayType(string word) => word switch
        {
            "FDR" or "II" => word,
            "JR" => "Jr.",
            _ => Types.TryGetValue(word, out var type) ? type : Capitalize(word),
        };

        private static string Ordinal(int number) => number + ((number % 100) is >= 11 and <= 13 ? "th" : (number % 10) switch
        {
            1 => "st",
            2 => "nd",
            3 => "rd",
            _ => "th",
        });

        /// <summary>
        /// A word with a capital first, and after a hyphen, O' or Mc: O'Brien, McGuinness.
        /// </summary>
        private static string Capitalize(string word) =>
            CapitalPattern().Replace(word.ToLowerInvariant(), m => m.Groups[1].Value switch
            {
                "mc" => "Mc" + m.Groups[2].Value.ToUpperInvariant(),
                var before => before.ToUpperInvariant() + m.Groups[2].Value.ToUpperInvariant(),
            });

        private static string[] Choices(string word, bool leading)
        {
            if (!Directions.TryGetValue(word, out var other))
            {
                return [word];
            }

            // Leading: the word, then the letter; trailing: the letter, then the word
            var letter = word.Length == 1 ? word : other;
            var full = word.Length == 1 ? other : word;
            return leading ? [full, letter] : [letter, full];
        }

        private static string Word(string word)
        {
            // 42nd, 1st, 3rd, 5th: the figure alone
            var ordinal = OrdinalPattern().Match(word);
            if (ordinal.Success)
            {
                return ordinal.Groups[1].Value;
            }

            return Words.TryGetValue(word, out var replacement) ? replacement : word;
        }

        [GeneratedRegex(@"[A-Za-z0-9'\-]+")]
        private static partial Regex WordPattern();

        [GeneratedRegex(@"^(\d+)(?:ST|[NR]D|TH)$", RegexOptions.IgnoreCase)]
        private static partial Regex OrdinalPattern();

        [GeneratedRegex(@"^[A-Za-z0-9 .'\-]+$")]
        private static partial Regex AllowedPattern();

        [GeneratedRegex(@"^(mc|o'|)([a-z])|(?<=-)()([a-z])")]
        private static partial Regex CapitalPattern();
    }
}
