using System;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;

namespace MultiCam
{
    /// <summary>One Bible translation, kept in memory so searching is instant and needs no internet.</summary>
    public class BibleVersion
    {
        public readonly string Code;
        public readonly string Name;
        public readonly int[] Book, Chapter, Verse;
        public readonly string[] Text;
        readonly Dictionary<int, int> chapterStart = new Dictionary<int, int>();
        readonly Dictionary<int, int> chapterLength = new Dictionary<int, int>();
        Dictionary<string, int[]> index;
        string[] words;
        readonly object indexLock = new object();

        public BibleVersion(string code, string name, TextReader reader)
        {
            Code = code;
            Name = name;
            var book = new List<int>(); var chapter = new List<int>(); var verse = new List<int>(); var text = new List<string>();
            string line;
            while ((line = reader.ReadLine()) != null)
            {
                var parts = line.Split(new[] { '\t' }, 4);
                if (parts.Length < 4) continue;
                book.Add(int.Parse(parts[0])); chapter.Add(int.Parse(parts[1])); verse.Add(int.Parse(parts[2])); text.Add(parts[3]);
            }
            Book = book.ToArray(); Chapter = chapter.ToArray(); Verse = verse.ToArray(); Text = text.ToArray();
            for (int i = 0; i < Book.Length; i++)
            {
                int key = Book[i] * 1000 + Chapter[i];
                if (!chapterStart.ContainsKey(key)) { chapterStart[key] = i; chapterLength[key] = 0; }
                chapterLength[key]++;
            }
        }

        public int Count { get { return Text.Length; } }

        public int ChaptersIn(int book)
        {
            int n = 0;
            while (chapterStart.ContainsKey(book * 1000 + n + 1)) n++;
            return n;
        }

        /// <summary>The index of the first verse of a chapter, or -1.</summary>
        public int ChapterStart(int book, int chapter, out int length)
        {
            int key = book * 1000 + chapter, start;
            if (!chapterStart.TryGetValue(key, out start)) { length = 0; return -1; }
            length = chapterLength[key];
            return start;
        }

        /// <summary>The index of a verse, or -1.</summary>
        public int Find(int book, int chapter, int verse)
        {
            int length;
            int start = ChapterStart(book, chapter, out length);
            if (start < 0) return -1;
            for (int i = start; i < start + length; i++) if (Verse[i] == verse) return i;
            return -1;
        }

        public string Reference(int i)
        {
            return Bible.BookNames[Book[i]] + " " + Chapter[i] + ":" + Verse[i];
        }

        // ------------------------------------------------------------ search

        static readonly HashSet<string> Small = new HashSet<string>(new[] {
            "the", "a", "an", "and", "of", "to", "in", "is", "it", "that", "for", "with", "as", "be", "by", "on", "at", "or",
            "but", "not", "unto", "shall", "thou", "thee", "thy", "ye", "he", "his", "him", "i", "my", "me", "you", "your",
            "they", "them", "their", "we", "us", "our", "are", "was", "were", "from", "this", "so", "all", "who", "which" });

        public static List<string> Words(string text)
        {
            var list = new List<string>();
            var word = new StringBuilder();
            foreach (char c in text.ToLowerInvariant() + " ")
            {
                if (char.IsLetterOrDigit(c)) word.Append(c);
                else if (c == '\'' || c == '’') continue;
                else if (word.Length > 0) { list.Add(word.ToString()); word.Length = 0; }
            }
            return list;
        }

        public void PrepareIndex() { BuildIndex(); }

        void BuildIndex()
        {
            lock (indexLock)
            {
                if (index != null) return;
                var temp = new Dictionary<string, List<int>>();
                for (int i = 0; i < Text.Length; i++)
                {
                    var seen = new HashSet<string>();
                    foreach (var w in Words(Text[i]))
                    {
                        if (!seen.Add(w)) continue;
                        List<int> list;
                        if (!temp.TryGetValue(w, out list)) { list = new List<int>(); temp[w] = list; }
                        list.Add(i);
                    }
                }
                var result = new Dictionary<string, int[]>(temp.Count);
                foreach (var pair in temp) result[pair.Key] = pair.Value.ToArray();
                words = new string[result.Count];
                result.Keys.CopyTo(words, 0);
                index = result;
            }
        }

        /// <summary>Verses that contain the typed words (the start of a word is enough). Best matches first.</summary>
        public List<int> Search(string query, out string corrected, int max)
        {
            corrected = null;
            BuildIndex();
            var typed = Words(query);
            var terms = typed.FindAll(w => !Small.Contains(w));
            if (terms.Count == 0) terms = typed;
            var results = new List<int>();
            if (terms.Count == 0) return results;

            results = Run(terms, typed, max);
            if (results.Count == 0)
            {
                // maybe a spelling mistake: replace words that do not exist by the closest real word
                var fixedTerms = new List<string>();
                bool changed = false;
                foreach (var t in terms)
                {
                    if (HasWordStarting(t)) { fixedTerms.Add(t); continue; }
                    string best = Closest(t);
                    if (best == null) { fixedTerms.Add(t); continue; }
                    fixedTerms.Add(best);
                    changed = true;
                }
                if (changed)
                {
                    results = Run(fixedTerms, fixedTerms, max);
                    if (results.Count > 0) corrected = string.Join(" ", fixedTerms.ToArray());
                }
            }
            return results;
        }

        bool HasWordStarting(string prefix)
        {
            foreach (var w in words) if (w.StartsWith(prefix, StringComparison.Ordinal)) return true;
            return false;
        }

        string Closest(string term)
        {
            string best = null;
            int bestDistance = 3;
            foreach (var w in words)
            {
                if (Math.Abs(w.Length - term.Length) > 2 || w[0] != term[0]) continue;
                int d = Distance(term, w, bestDistance);
                if (d < bestDistance) { bestDistance = d; best = w; if (d == 1) break; }
            }
            return best;
        }

        static int Distance(string a, string b, int limit)
        {
            var previous = new int[b.Length + 1];
            var current = new int[b.Length + 1];
            for (int j = 0; j <= b.Length; j++) previous[j] = j;
            for (int i = 1; i <= a.Length; i++)
            {
                current[0] = i;
                int rowMin = current[0];
                for (int j = 1; j <= b.Length; j++)
                {
                    int cost = a[i - 1] == b[j - 1] ? 0 : 1;
                    current[j] = Math.Min(Math.Min(current[j - 1] + 1, previous[j] + 1), previous[j - 1] + cost);
                    if (current[j] < rowMin) rowMin = current[j];
                }
                if (rowMin >= limit) return limit;
                var swap = previous; previous = current; current = swap;
            }
            return previous[b.Length];
        }

        List<int> Run(List<string> terms, List<string> phraseWords, int max)
        {
            var score = new Dictionary<int, int>();
            foreach (var term in terms)
            {
                var matched = new HashSet<int>();
                foreach (var w in words)
                {
                    if (!w.StartsWith(term, StringComparison.Ordinal)) continue;
                    foreach (var v in index[w]) matched.Add(v);
                }
                foreach (var v in matched)
                {
                    int s;
                    score.TryGetValue(v, out s);
                    score[v] = s + 1;
                }
            }
            int needed = terms.Count <= 2 ? terms.Count : Math.Max(2, terms.Count - 1);
            string phrase = string.Join(" ", phraseWords.ToArray());
            var found = new List<KeyValuePair<int, long>>();
            foreach (var pair in score)
            {
                if (pair.Value < needed) continue;
                long rank = (long)pair.Value * 1000000;
                string plain = string.Join(" ", Words(Text[pair.Key]).ToArray());
                if (plain.Contains(phrase)) rank += 500000;
                rank -= Math.Min(Text[pair.Key].Length, 400) * 100;     // shorter verses first
                rank -= pair.Key / 1000;                                // then Bible order
                found.Add(new KeyValuePair<int, long>(pair.Key, rank));
            }
            found.Sort((x, y) => y.Value.CompareTo(x.Value));
            var list = new List<int>();
            for (int i = 0; i < found.Count && i < max; i++) list.Add(found[i].Key);
            return list;
        }
    }

    /// <summary>A typed reference such as "Psalm 103:1-5" or "1 cor 13".</summary>
    public struct BibleReference
    {
        public int Book, Chapter, FromVerse, ToVerse;     // verses are 0 when only a chapter was typed
    }

    public static class Bible
    {
        public static readonly string[] Codes = { "KJV", "WEB" };
        public static readonly string[] Names = { "King James Version", "World English Bible" };

        public static readonly string[] BookNames =
        {
            "Genesis", "Exodus", "Leviticus", "Numbers", "Deuteronomy", "Joshua", "Judges", "Ruth", "1 Samuel", "2 Samuel",
            "1 Kings", "2 Kings", "1 Chronicles", "2 Chronicles", "Ezra", "Nehemiah", "Esther", "Job", "Psalms", "Proverbs",
            "Ecclesiastes", "Song of Solomon", "Isaiah", "Jeremiah", "Lamentations", "Ezekiel", "Daniel", "Hosea", "Joel", "Amos",
            "Obadiah", "Jonah", "Micah", "Nahum", "Habakkuk", "Zephaniah", "Haggai", "Zechariah", "Malachi", "Matthew",
            "Mark", "Luke", "John", "Acts", "Romans", "1 Corinthians", "2 Corinthians", "Galatians", "Ephesians", "Philippians",
            "Colossians", "1 Thessalonians", "2 Thessalonians", "1 Timothy", "2 Timothy", "Titus", "Philemon", "Hebrews", "James",
            "1 Peter", "2 Peter", "1 John", "2 John", "3 John", "Jude", "Revelation"
        };

        static readonly string[] Short =
        {
            "gen ge gn", "exo ex exod", "lev le lv", "num nu nm numb", "deut dt de deu", "josh jos jsh", "judg jdg jg jdgs", "ruth rth ru",
            "1sam 1sa 1sm 1s", "2sam 2sa 2sm 2s", "1kgs 1ki 1k 1kin", "2kgs 2ki 2k 2kin", "1chron 1chr 1ch", "2chron 2chr 2ch",
            "ezra ezr", "neh ne", "est esth", "job jb", "ps psa psm pss psalm psalms", "prov pro prv pr", "eccles eccl ecc ec qoh",
            "song sos sng songofsongs songofsolomon canticles", "isa is", "jer je jr", "lam la", "ezek eze ezk", "dan da dn",
            "hos ho", "joel joe jl", "amos am amo", "obad ob oba", "jonah jon jnh", "mic mc", "nah na", "hab hb", "zeph zep zp",
            "hag hg", "zech zec zc", "mal ml", "matt mat mt", "mark mrk mar mk mr", "luke luk lk", "john joh jhn jn", "acts act ac",
            "rom ro rm", "1cor 1co", "2cor 2co", "gal ga", "eph ephes", "phil php pp", "col", "1thess 1thes 1th", "2thess 2thes 2th",
            "1tim 1ti 1tm", "2tim 2ti 2tm", "titus tit", "philem phm pm", "heb", "james jas jm", "1pet 1pe 1pt", "2pet 2pe 2pt",
            "1john 1jn 1jo 1joh 1jhn", "2john 2jn 2jo 2joh 2jhn", "3john 3jn 3jo 3joh 3jhn", "jude jud jd", "rev re rv revelations apocalypse"
        };

        static Dictionary<string, int> aliases;

        static Dictionary<string, int> Aliases()
        {
            if (aliases != null) return aliases;
            var map = new Dictionary<string, int>();
            for (int i = 0; i < 66; i++)
            {
                map[BookNames[i].ToLowerInvariant().Replace(" ", "")] = i;
                foreach (var a in Short[i].Split(' ')) map[a] = i;
            }
            aliases = map;
            return map;
        }

        static readonly Regex ReferencePattern = new Regex(
            @"^\s*([1-3]?\s*[a-z][a-z ]*?)\s*(\d+)\s*(?:[:.,\s]\s*(\d+)\s*(?:[-–—]\s*(\d+))?)?\s*$", RegexOptions.IgnoreCase);

        /// <summary>Understands "John 3:16", "ps 103:1-5", "1 cor 13", "first john 4:8". False if it is not a reference.</summary>
        public static bool TryParse(string text, out BibleReference reference)
        {
            reference = new BibleReference();
            string t = (text ?? "").ToLowerInvariant().Replace(".", " ");
            t = Regex.Replace(t, @"\bfirst\b", "1");
            t = Regex.Replace(t, @"\bsecond\b", "2");
            t = Regex.Replace(t, @"\bthird\b", "3");
            t = Regex.Replace(t, @"\s+", " ");
            var m = ReferencePattern.Match(t);
            if (!m.Success) return false;
            string key = m.Groups[1].Value.Replace(" ", "");
            int book;
            if (!Aliases().TryGetValue(key, out book)) return false;
            reference.Book = book;
            reference.Chapter = int.Parse(m.Groups[2].Value);
            if (m.Groups[3].Success)
            {
                reference.FromVerse = int.Parse(m.Groups[3].Value);
                reference.ToVerse = m.Groups[4].Success ? int.Parse(m.Groups[4].Value) : reference.FromVerse;
                if (reference.ToVerse < reference.FromVerse) reference.ToVerse = reference.FromVerse;
            }
            return true;
        }

        // ------------------------------------------------------------ loading

        static readonly Dictionary<string, BibleVersion> loaded = new Dictionary<string, BibleVersion>();
        static readonly object loadLock = new object();
        static volatile bool ready;
        static volatile string loadError;
        static bool started;

        public static bool Ready { get { return ready; } }
        public static string LoadError { get { return loadError; } }

        public static BibleVersion Get(string code)
        {
            lock (loadLock)
            {
                BibleVersion v;
                return loaded.TryGetValue(code, out v) ? v : null;
            }
        }

        /// <summary>Reads the Bible texts inside MultiCam on a background thread.</summary>
        public static void StartLoading()
        {
            lock (loadLock)
            {
                if (started) return;
                started = true;
            }
            var thread = new Thread(LoadAll) { IsBackground = true, Name = "bible" };
            thread.Start();
        }

        public static void LoadAll()
        {
            try
            {
                for (int i = 0; i < Codes.Length; i++)
                {
                    using (var stream = Assembly.GetExecutingAssembly().GetManifestResourceStream("MultiCam." + Codes[i].ToLowerInvariant() + ".txt"))
                    {
                        if (stream == null) throw new InvalidOperationException("The Bible texts are missing from this copy of MultiCam.");
                        using (var reader = new StreamReader(stream, Encoding.UTF8))
                        {
                            var version = new BibleVersion(Codes[i], Names[i], reader);
                            version.PrepareIndex();
                            lock (loadLock) loaded[Codes[i]] = version;
                        }
                    }
                }
                ready = true;
            }
            catch (Exception e)
            {
                loadError = e.Message;
            }
        }
    }
}
