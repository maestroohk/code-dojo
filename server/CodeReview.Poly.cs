using System.Text.RegularExpressions;

namespace CodeDojo;

/// <summary>
/// The reviewer for SQL, Python, TypeScript and JavaScript. There is no compiler for these in the server, so the rules
/// are deliberately few and simple: each one is a well-known review comment that can be recognised from the text once
/// comments and string contents are masked out (so a "SELECT *" inside a string or a comment is never reported).
/// </summary>
public static partial class CodeReview
{
    static readonly Rule[] PolyRules =
    [
        // ---- SQL
        new("update-without-where", "sql", ShouldFix, "UPDATE or DELETE without WHERE"),
        new("null-compare", "sql", MustFix, "= NULL instead of IS NULL"),
        new("implicit-join", "sql", ShouldFix, "Comma join (FROM a, b)"),
        new("non-sargable", "sql", ShouldFix, "Function on a column in WHERE: the index cannot be used"),
        new("not-in-subquery", "sql", ShouldFix, "NOT IN (subquery) breaks on NULL"),
        new("insert-without-columns", "sql", ShouldFix, "INSERT without a column list"),
        new("limit-without-order", "sql", ShouldFix, "LIMIT without ORDER BY"),
        new("select-star", "sql", Nit, "SELECT *"),
        new("leading-wildcard", "sql", Nit, "LIKE '%...' cannot use an index"),
        new("order-by-ordinal", "sql", Nit, "ORDER BY column number"),
        new("keyword-case", "sql", Nit, "Keywords in mixed case"),
        // ---- Python
        new("mutable-default", "python", MustFix, "Mutable default argument"),
        new("swallowed-exception", "python", MustFix, "except: pass"),
        new("is-literal", "python", MustFix, "is used to compare with a literal"),
        new("eval", "python", MustFix, "eval / exec"),
        new("bare-except", "python", ShouldFix, "Bare except:"),
        new("none-compare", "python", ShouldFix, "== None instead of is None"),
        new("open-without-with", "python", ShouldFix, "open() without with"),
        new("import-star", "python", ShouldFix, "from module import *"),
        new("shadowed-builtin", "python", ShouldFix, "A built-in name is reassigned"),
        new("global-statement", "python", ShouldFix, "global statement"),
        new("bool-compare", "python", Nit, "== True / == False"),
        new("type-compare", "python", Nit, "type(x) == instead of isinstance"),
        new("range-len", "python", Nit, "for i in range(len(xs))"),
        new("naming-convention", "python", Nit, "Name does not follow PEP 8"),
        new("unused-import", "python", Nit, "Unused import"),
        new("lambda-assignment", "python", Nit, "A lambda assigned to a name"),
        new("string-concat-loop", "python", Nit, "String built with += in a loop"),
        new("pointless-fstring", "python", Nit, "f-string with nothing to format"),
        new("todo-comment", "python", Nit, "TODO left in finished code"),
        // ---- TypeScript / JavaScript
        new("async-promise-executor", "typescript", MustFix, "new Promise(async ...)"),
        new("empty-catch", "typescript", MustFix, "Empty catch block"),
        new("eval", "typescript", MustFix, "eval / new Function"),
        new("any", "typescript", ShouldFix, "any switches type checking off"),
        new("loose-equality", "typescript", ShouldFix, "== instead of ==="),
        new("var", "typescript", ShouldFix, "var instead of let / const"),
        new("unawaited-promise", "typescript", ShouldFix, "Async function called without await"),
        new("foreach-async", "typescript", ShouldFix, "forEach with an async callback"),
        new("ts-ignore", "typescript", ShouldFix, "@ts-ignore"),
        new("throw-literal", "typescript", ShouldFix, "throw of a string instead of an Error"),
        new("inner-html", "typescript", ShouldFix, "innerHTML built from values"),
        new("double-cast", "typescript", ShouldFix, "as unknown as"),
        new("non-null-assertion", "typescript", Nit, "Non-null assertion (!)"),
        new("prefer-const", "typescript", Nit, "let that is never reassigned"),
        new("banned-type", "typescript", Nit, "Function / Object as a type"),
        new("global-isnan", "typescript", Nit, "isNaN() coerces its argument"),
        new("todo-comment", "typescript", Nit, "TODO left in finished code"),
        new("async-promise-executor", "javascript", MustFix, "new Promise(async ...)"),
        new("empty-catch", "javascript", MustFix, "Empty catch block"),
        new("eval", "javascript", MustFix, "eval / new Function"),
        new("loose-equality", "javascript", ShouldFix, "== instead of ==="),
        new("var", "javascript", ShouldFix, "var instead of let / const"),
        new("unawaited-promise", "javascript", ShouldFix, "Async function called without await"),
        new("foreach-async", "javascript", ShouldFix, "forEach with an async callback"),
        new("throw-literal", "javascript", ShouldFix, "throw of a string instead of an Error"),
        new("inner-html", "javascript", ShouldFix, "innerHTML built from values"),
        new("prefer-const", "javascript", Nit, "let that is never reassigned"),
        new("global-isnan", "javascript", Nit, "isNaN() coerces its argument"),
        new("todo-comment", "javascript", Nit, "TODO left in finished code"),
    ];

    static Regex Rx(string pattern, RegexOptions options = RegexOptions.None) =>
        new(pattern, options | RegexOptions.CultureInvariant, TimeSpan.FromSeconds(1));

    /// <summary>Source text with comments and string contents blanked (same length, same line breaks), and where the comments were.</summary>
    sealed class Src
    {
        public string Code { get; }
        public string Masked { get; }
        public List<(int Start, int Length)> Comments { get; } = [];
        public string[] Lines { get; }
        public string[] MaskedLines { get; }
        readonly int[] starts;
        readonly List<Finding> findings;

        public Src(string code, string language, List<Finding> findings)
        {
            Code = code;
            this.findings = findings;
            Masked = Mask(code, language, Comments);
            Lines = code.Split('\n');
            MaskedLines = Masked.Split('\n');
            starts = new int[Lines.Length];
            for (var i = 1; i < Lines.Length; i++) starts[i] = starts[i - 1] + Lines[i - 1].Length + 1;
        }

        public int LineOf(int index)
        {
            var at = Array.BinarySearch(starts, index);
            return (at >= 0 ? at : ~at - 1) + 1;
        }

        public int StartOf(int line) => starts[line - 1];
        public int Count(string rule) => findings.Count(f => f.Rule == rule);

        /// <summary>A finding on the text at [index, index + length): that text is the quoted snippet.</summary>
        public void Add(string rule, string severity, int index, int length, string title, string why, string? suggestion = null, string? kind = null)
        {
            var line = LineOf(index);
            if (findings.Any(f => f.Rule == rule && f.Line == line)) return;
            var text = Code.Substring(index, Math.Min(length, Code.Length - index));
            findings.Add(new Finding(rule, severity, line, LineOf(index + Math.Max(0, length - 1)), Quote(text), title, why, suggestion, suggestion is null ? null : kind ?? "example"));
        }

        /// <summary>A finding about a whole line.</summary>
        public void AddLine(string rule, string severity, int line, string title, string why, string? suggestion = null, string? kind = null)
        {
            var text = Lines[line - 1];
            var lead = text.Length - text.TrimStart().Length;
            Add(rule, severity, StartOf(line) + lead, text.Trim().Length, title, why, suggestion, kind);
        }
    }

    // ---------------------------------------------------------------- masking

    static string Mask(string code, string language, List<(int Start, int Length)> comments)
    {
        var o = code.ToCharArray();
        var n = code.Length;
        void Blank(int from, int to) { for (var k = from; k < to && k < n; k++) if (o[k] != '\n') o[k] = ' '; }
        void Comment(int from, int to) { comments.Add((from, Math.Min(to, n) - from)); Blank(from, to); }
        int LineEnd(int from) { var e = code.IndexOf('\n', from); return e < 0 ? n : e; }
        var i = 0;
        var lastSignificant = '\0';   // JavaScript: decides whether a "/" starts a regex literal
        while (i < n)
        {
            var ch = code[i];
            var next = i + 1 < n ? code[i + 1] : '\0';
            if (language == "sql")
            {
                if (ch == '-' && next == '-') { var e = LineEnd(i); Comment(i, e); i = e; continue; }
                if (ch == '/' && next == '*') { var e = code.IndexOf("*/", i + 2, StringComparison.Ordinal); e = e < 0 ? n : e + 2; Comment(i, e); i = e; continue; }
                if (ch == '\'')
                {
                    var j = i + 1;
                    while (j < n) { if (code[j] == '\'') { if (j + 1 < n && code[j + 1] == '\'') { j += 2; continue; } break; } j++; }
                    Blank(i + 1, j); i = Math.Min(n, j + 1); continue;
                }
                i++; continue;
            }
            if (language == "python")
            {
                if (ch == '#') { var e = LineEnd(i); Comment(i, e); i = e; continue; }
                if (ch is '"' or '\'')
                {
                    // The prefix letters just before the quote (f, r, b, u in any mix) tell whether it is an f-string.
                    var p = i - 1;
                    while (p >= 0 && "fFrRbBuU".Contains(code[p]) && i - p <= 2) p--;
                    var prefix = code[(p + 1)..i];
                    var prefixIsWord = p >= 0 && (char.IsLetterOrDigit(code[p]) || code[p] == '_');
                    var formatted = !prefixIsWord && prefix.Contains('f', StringComparison.OrdinalIgnoreCase);
                    var triple = i + 2 < n && code[i + 1] == ch && code[i + 2] == ch;
                    var open = triple ? 3 : 1;
                    var j = i + open;
                    var depth = 0;
                    while (j < n)
                    {
                        if (code[j] == '\\') { if (depth == 0) Blank(j, j + 2); j += 2; continue; }
                        if (!triple && code[j] == '\n') break;
                        if (formatted && code[j] == '{') { if (j + 1 < n && code[j + 1] == '{' && depth == 0) { Blank(j, j + 2); j += 2; continue; } depth++; j++; continue; }
                        if (formatted && code[j] == '}' && depth > 0) { depth--; j++; continue; }
                        if (code[j] == ch && depth == 0 && (!triple || (j + 2 < n && code[j + 1] == ch && code[j + 2] == ch))) break;
                        if (depth == 0) Blank(j, j + 1);   // inside {…} of an f-string the expression stays visible
                        j++;
                    }
                    i = Math.Min(n, j + open); continue;
                }
                i++; continue;
            }
            // JavaScript / TypeScript
            if (ch == '/' && next == '/') { var e = LineEnd(i); Comment(i, e); i = e; continue; }
            if (ch == '/' && next == '*') { var e = code.IndexOf("*/", i + 2, StringComparison.Ordinal); e = e < 0 ? n : e + 2; Comment(i, e); i = e; continue; }
            if (ch is '"' or '\'')
            {
                var j = i + 1;
                while (j < n && code[j] != ch && code[j] != '\n') j += code[j] == '\\' ? 2 : 1;
                Blank(i + 1, j); i = Math.Min(n, j + 1); lastSignificant = ch; continue;
            }
            if (ch == '`')
            {
                var j = i + 1;
                var depth = 0;
                while (j < n)
                {
                    if (code[j] == '\\') { if (depth == 0) Blank(j, j + 2); j += 2; continue; }
                    if (depth == 0 && code[j] == '$' && j + 1 < n && code[j + 1] == '{') { depth = 1; j += 2; continue; }
                    if (depth > 0 && code[j] == '{') { depth++; j++; continue; }
                    if (depth > 0 && code[j] == '}') { depth--; j++; continue; }
                    if (depth == 0 && code[j] == '`') break;
                    if (depth == 0) Blank(j, j + 1);
                    j++;
                }
                i = Math.Min(n, j + 1); lastSignificant = '`'; continue;
            }
            if (ch == '/' && (lastSignificant == '\0' || "(,=:[!&|?{};+-*%<>~^".Contains(lastSignificant) || EndsWithKeyword(code, i)))
            {
                // A regex literal: /…/flags, with [...] classes that may hold a slash.
                var j = i + 1;
                var inClass = false;
                var ok = false;
                while (j < n && code[j] != '\n')
                {
                    if (code[j] == '\\') { j += 2; continue; }
                    if (code[j] == '[') inClass = true;
                    else if (code[j] == ']') inClass = false;
                    else if (code[j] == '/' && !inClass) { ok = true; break; }
                    j++;
                }
                if (ok) { Blank(i + 1, j); i = j + 1; lastSignificant = '/'; continue; }
            }
            if (!char.IsWhiteSpace(ch)) lastSignificant = ch;
            i++;
        }
        return new string(o);
    }

    static bool EndsWithKeyword(string code, int at)
    {
        var e = at;
        while (e > 0 && code[e - 1] is ' ' or '\t') e--;
        var s = e;
        while (s > 0 && char.IsLetter(code[s - 1])) s--;
        return code[s..e] is "return" or "typeof" or "case" or "in" or "of" or "throw" or "void" or "delete" or "await" or "yield";
    }

    // ---------------------------------------------------------------- SQL

    static readonly Regex SqlSelectStar = Rx(@"\bSELECT\s+(?:DISTINCT\s+)?(?:\w+\.)?\*", RegexOptions.IgnoreCase);
    static readonly Regex SqlFrom = Rx(@"\bFROM\b", RegexOptions.IgnoreCase);
    static readonly Regex SqlClauseWord = Rx(@"\G(WHERE|GROUP|ORDER|LIMIT|HAVING|UNION|EXCEPT|INTERSECT|INNER|LEFT|RIGHT|FULL|CROSS|JOIN|NATURAL|ON|WINDOW|RETURNING|SET|VALUES|SELECT)\b", RegexOptions.IgnoreCase);
    static readonly Regex SqlFunctionInWhere = Rx(@"\b(?:WHERE|AND|OR|ON)\s+(?:NOT\s+)?(UPPER|LOWER|SUBSTR|SUBSTRING|DATE|DATETIME|STRFTIME|YEAR|MONTH|DAY|TRIM|LTRIM|RTRIM|LENGTH|ABS|ROUND|CAST|DATEPART|TO_CHAR|EXTRACT)\s*\(", RegexOptions.IgnoreCase);
    static readonly Regex SqlComparison = Rx(@"\G\s*(=|<>|!=|<=|>=|<|>|LIKE\b|IN\b|BETWEEN\b|NOT\s+(LIKE|IN|BETWEEN)\b)", RegexOptions.IgnoreCase);
    static readonly Regex SqlNotIn = Rx(@"\bNOT\s+IN\s*\(\s*SELECT\b", RegexOptions.IgnoreCase);
    static readonly Regex SqlNullCompare = Rx(@"(<>|!=|=)\s*NULL\b", RegexOptions.IgnoreCase);
    static readonly Regex SqlContext = Rx(@"\b(SET|WHERE|HAVING|ON|WHEN)\b", RegexOptions.IgnoreCase | RegexOptions.RightToLeft);
    static readonly Regex SqlOrdinal = Rx(@"\bORDER\s+BY\s+\d+\b(\s+(ASC|DESC)\b)?(\s*,\s*\d+\b(\s+(ASC|DESC)\b)?)*", RegexOptions.IgnoreCase);
    static readonly Regex SqlInsert = Rx(@"\bINSERT\s+(?:OR\s+\w+\s+)?INTO\s+[\w.""\[\]`]+\s+(VALUES|SELECT)\b", RegexOptions.IgnoreCase);
    static readonly Regex SqlLike = Rx(@"\bLIKE\s+'", RegexOptions.IgnoreCase);
    static readonly Regex SqlKeyword = Rx(@"\b(select|from|where|join|group\s+by|order\s+by|insert\s+into|update|delete|having|limit|values)\b", RegexOptions.IgnoreCase);
    static readonly Regex SqlAllRows = Rx(@"\b(all|every)\s+rows?\b|\bon purpose\b|\bintentional", RegexOptions.IgnoreCase);

    static void Sql(string code, List<Finding> findings, List<string> good)
    {
        var s = new Src(code, "sql", findings);
        var m = s.Masked;

        // Statement by statement.
        var start = 0;
        var statements = new List<(int Start, string Text)>();
        for (var i = 0; i <= m.Length; i++)
            if (i == m.Length || m[i] == ';') { if (m[start..i].Trim().Length > 0) statements.Add((start, m[start..i])); start = i + 1; }

        foreach (var (at, text) in statements)
        {
            var lead = text.Length - text.TrimStart().Length;
            var head = text.TrimStart();
            var isUpdate = Regex.IsMatch(head, @"^UPDATE\b", RegexOptions.IgnoreCase) && Regex.IsMatch(text, @"\bSET\b", RegexOptions.IgnoreCase);
            var isDelete = Regex.IsMatch(head, @"^DELETE\s+FROM\b", RegexOptions.IgnoreCase);
            if ((isUpdate || isDelete) && !Regex.IsMatch(text, @"\bWHERE\b", RegexOptions.IgnoreCase))
            {
                // "-- all rows on purpose" next to it is the author saying so.
                var original = code.Substring(Math.Max(0, at - 80), Math.Min(code.Length - Math.Max(0, at - 80), text.Length + 160));
                if (!SqlAllRows.IsMatch(original))
                    s.Add("update-without-where", ShouldFix, at + lead, head.TrimEnd().Length,
                        isUpdate ? "UPDATE with no WHERE changes every row" : "DELETE with no WHERE removes every row",
                        "This statement touches the whole table. Run against production by mistake it is the classic incident: every customer gets the same email address, or the orders table is empty. A reviewer stops at any UPDATE or DELETE without a WHERE and asks whether every row is really meant. If it is, say so in a comment (`-- all rows on purpose`) so the next reader does not have to ask.",
                        head.TrimEnd().Split('\n')[0].Trim() + "\nWHERE id = ?;   -- the rows you mean");
            }
            if (Regex.IsMatch(text, @"\bLIMIT\s+\d", RegexOptions.IgnoreCase) && !Regex.IsMatch(text, @"\bORDER\s+BY\b", RegexOptions.IgnoreCase)
                && !Regex.IsMatch(text, @"\bEXISTS\b", RegexOptions.IgnoreCase) && Regex.Match(text, @"\bLIMIT\s+\d+", RegexOptions.IgnoreCase) is { Success: true } lim)
                s.Add("limit-without-order", ShouldFix, at + lim.Index, lim.Length, "LIMIT without ORDER BY: which rows?",
                    "Without ORDER BY the database may return rows in any order, and that order changes with the query plan, an index, or a new version. \"The first 10\" is then a different 10 from one day to the next: flaky tests and pages that skip or repeat rows. Order by something unique.",
                    "ORDER BY id\n" + m.Substring(at + lim.Index, lim.Length));
        }

        foreach (Match x in SqlSelectStar.Matches(m))
        {
            if (Regex.IsMatch(m[..x.Index], @"EXISTS\s*\(\s*$", RegexOptions.IgnoreCase)) continue;
            var statement = statements.LastOrDefault(st => st.Start <= x.Index).Text ?? "";
            var joins = Regex.IsMatch(statement, @"\bJOIN\b", RegexOptions.IgnoreCase);
            s.Add("select-star", joins ? ShouldFix : Nit, x.Index, x.Length, joins ? "`SELECT *` across a join" : "`SELECT *` returns every column",
                (joins ? "Across a join `*` returns every column of every table, including two columns called `id`: code reading the result by name picks one of them at random. " : "")
                + "Fine for a quick look at a table. In application code it reads columns nobody uses (more I/O, no covering index), and the result changes shape whenever someone adds a column, which breaks code that reads by position. Name the columns you need.",
                "SELECT id, name   -- only the columns this query is for");
        }

        foreach (Match x in SqlFrom.Matches(m))
        {
            var depth = 0;
            for (var i = x.Index + x.Length; i < m.Length; i++)
            {
                var ch = m[i];
                if (ch == '(') depth++;
                else if (ch == ')') { if (--depth < 0) break; }
                else if (ch == ';') break;
                else if (depth == 0 && char.IsLetter(ch) && (i == 0 || !char.IsLetterOrDigit(m[i - 1]) && m[i - 1] != '_') && SqlClauseWord.IsMatch(m, i)) break;
                else if (ch == ',' && depth == 0)
                {
                    s.Add("implicit-join", ShouldFix, x.Index, i - x.Index + 1, "Comma join: the join condition lives far away in WHERE",
                        "`FROM a, b` is the pre-1992 join syntax. The condition that links the tables sits in WHERE among the filters; leave it out (easy when a third table is added) and the query still runs, as a cross join that returns every combination. `JOIN ... ON` keeps each condition next to its table, and forgetting it is a syntax error.",
                        "FROM a\nJOIN b ON b.a_id = a.id");
                    break;
                }
            }
        }

        foreach (Match x in SqlFunctionInWhere.Matches(m))
        {
            var open = x.Index + x.Length - 1;
            var depth = 0;
            var close = -1;
            for (var i = open; i < m.Length; i++)
            {
                if (m[i] == '(') depth++;
                else if (m[i] == ')' && --depth == 0) { close = i; break; }
            }
            if (close < 0 || !SqlComparison.IsMatch(m, close + 1)) continue;
            var inside = m[(open + 1)..close];
            var column = Regex.Match(inside, @"(?<![\w'])[A-Za-z_][\w.]*\b(?!\s*\()");
            if (!column.Success || Regex.IsMatch(column.Value, @"^(AS|INTEGER|TEXT|REAL|DATE|VARCHAR|INT|FROM)$", RegexOptions.IgnoreCase)) continue;
            var fn = x.Groups[1].Value.ToUpperInvariant();
            var call = x.Groups[1].Index;
            s.Add("non-sargable", ShouldFix, call, close - call + 1, $"`{fn}(...)` on the column stops the index from being used",
                $"An index on `{column.Value}` is sorted by the stored values, not by `{fn}` of them. Wrapping the column forces the database to compute the function for every row (a full scan), which is the difference between 2 ms and 20 s on a large table. Keep the column bare on one side: compare against a range, store the value already normalised, or create an index on the expression.",
                fn is "DATE" or "DATETIME" or "STRFTIME" or "YEAR" or "MONTH" or "DAY" or "DATEPART" or "TO_CHAR" or "EXTRACT"
                    ? $"WHERE {column.Value} >= '2026-01-01' AND {column.Value} < '2027-01-01'   -- a range the index can seek"
                    : $"CREATE INDEX ix_{column.Value.Split('.')[^1]}_{fn.ToLowerInvariant()} ON the_table ({fn}({column.Value}));   -- or store the normalised value");
        }

        foreach (Match x in SqlNotIn.Matches(m))
            s.Add("not-in-subquery", ShouldFix, x.Index, x.Length, "`NOT IN (SELECT ...)` returns nothing if the subquery yields one NULL",
                "`x NOT IN (1, 2, NULL)` is never true: comparing with NULL is unknown, so the whole filter drops every row. The query works until the day one NULL appears in that column, then silently returns an empty result. `NOT EXISTS` has no such trap and usually gets the better plan.",
                "WHERE NOT EXISTS (SELECT 1 FROM other o WHERE o.key = t.key)");

        foreach (Match x in SqlNullCompare.Matches(m))
        {
            var op = x.Groups[1].Value;
            if (op == "=" && SqlContext.Match(m, x.Index) is { Success: true } ctx && ctx.Value.Equals("SET", StringComparison.OrdinalIgnoreCase)) continue;   // SET col = NULL assigns
            if (op == "=" && !SqlContext.Match(m, x.Index).Success) continue;
            s.Add("null-compare", MustFix, x.Index, x.Length, $"`{op} NULL` is never true",
                "NULL means \"unknown\", and any comparison with unknown is unknown, which WHERE treats as false. The condition matches no rows at all, whatever the data. SQL has a dedicated test for it.",
                op == "=" ? "IS NULL" : "IS NOT NULL", "replace");
        }

        foreach (Match x in SqlOrdinal.Matches(m))
            s.Add("order-by-ordinal", Nit, x.Index, x.Length, "ORDER BY a column number",
                "`ORDER BY 2` sorts by whatever happens to be second in the SELECT list. Reorder or add a column and the query sorts by something else, with no error. Name the column (or its alias).",
                "ORDER BY total DESC   -- the column or alias by name");

        foreach (Match x in SqlInsert.Matches(m))
            s.Add("insert-without-columns", ShouldFix, x.Index, x.Length, "INSERT without a column list",
                "Without the column names the values go in by position. The day someone adds or reorders a column this either fails or, worse, succeeds with values in the wrong columns. Listing the columns also lets defaults and generated ids do their job.",
                "INSERT INTO the_table (name, email) VALUES (?, ?);");

        foreach (Match x in SqlLike.Matches(m))
            if (x.Index + x.Length < code.Length && code[x.Index + x.Length] == '%')
                s.Add("leading-wildcard", Nit, x.Index, Math.Min(code.Length - x.Index, x.Length + 12), "A pattern that starts with `%` scans the whole table",
                    "An index is sorted from the first character, so `LIKE 'abc%'` can seek but `LIKE '%abc'` cannot: every row is read and tested. That is fine on a few thousand rows. For \"contains\" search on a large table use full-text search (SQLite FTS5, PostgreSQL `tsvector` or a trigram index).");

        var keywords = SqlKeyword.Matches(m).ToList();
        var lower = keywords.Where(k => k.Value == k.Value.ToLowerInvariant()).ToList();
        var upper = keywords.Where(k => k.Value == k.Value.ToUpperInvariant()).ToList();
        if (lower.Count > 0 && upper.Count > 0)
        {
            var odd = lower.Count <= upper.Count ? lower[0] : upper[0];
            s.Add("keyword-case", Nit, odd.Index, odd.Length, "Keywords are in mixed case",
                $"Some keywords here are upper-case and some lower-case. Either style is fine; mixing them makes a query harder to scan and every diff noisier. Pick one (most teams and formatters use upper-case keywords).",
                lower.Count <= upper.Count ? odd.Value.ToUpperInvariant() : odd.Value.ToLowerInvariant(), "replace");
        }

        bool Has(string rule) => findings.Any(f => f.Rule == rule);
        if (Regex.IsMatch(m, @"\bJOIN\b[\s\S]*?\bON\b", RegexOptions.IgnoreCase) && !Has("implicit-join"))
            good.Add("Joins are explicit (`JOIN ... ON`): each condition sits next to the table it brings in.");
        if (Regex.IsMatch(m, @"\bSELECT\b", RegexOptions.IgnoreCase) && !Has("select-star"))
            good.Add("The SELECT names the columns it needs, so the result keeps its shape when the table changes.");
        if (Regex.IsMatch(m, @"^\s*WITH\b", RegexOptions.IgnoreCase))
            good.Add("A CTE (`WITH`) gives each step of the query a name, which reads top to bottom.");
        if (keywords.Count >= 3 && (lower.Count == 0 || upper.Count == 0) && m.Contains('\n'))
            good.Add("Consistent keyword case and one clause per line: easy to scan and easy to diff.");
    }

    // ---------------------------------------------------------------- Python

    static readonly string[] PyBuiltins = ["list", "dict", "str", "int", "set", "id", "input", "sum", "max", "min", "type", "len", "filter", "map", "object", "all", "any",
        "next", "iter", "hash", "dir", "vars", "format", "range", "tuple", "float", "bool", "bytes", "open", "print", "sorted", "zip", "file"];
    static readonly Regex PyShadow = Rx(@"^\s*(?:for\s+)?(" + string.Join("|", PyBuiltins) + @")\s*(?:=(?!=)|\bin\b)");
    static readonly Regex PyExcept = Rx(@"^(\s*)except\s*(?:(Exception|BaseException)\s*(?:as\s+\w+\s*)?)?:\s*(.*)$");
    static readonly Regex PyDef = Rx(@"^[ \t]*(?:async\s+)?def\s+(\w+)\s*\(", RegexOptions.Multiline);
    static readonly Regex PyMutableDefault = Rx(@"(\w+)\s*(?::(?:[^=,()\[\]]|\[[^\]]*\])+)?=\s*(\[|\{|list\(\)|dict\(\)|set\(\))");
    static readonly Regex PyNone = Rx(@"(==|!=)\s*None\b");
    static readonly Regex PyBool = Rx(@"\s*(==|!=)\s*(True|False)\b");
    static readonly Regex PyIsLiteral = Rx(@"\bis\s+(not\s+)?(-?\d[\w.]*|[fFrRbBuU]{0,2}[""'])");
    static readonly Regex PyTypeCompare = Rx(@"\btype\(\s*([\w.]+)\s*\)\s*(==|!=|is\s+not|is)\s+([\w.]+)");
    static readonly Regex PyRangeLen = Rx(@"^(\s*)for\s+(\w+)\s+in\s+range\(\s*len\(\s*([\w.]+)\s*\)\s*\)\s*:");
    static readonly Regex PyOpen = Rx(@"(?<![\w.])open\(");
    static readonly Regex PyImportStar = Rx(@"^\s*from\s+[\w.]+\s+import\s+\*");
    static readonly Regex PyCamelDef = Rx(@"^(?:async\s+)?def\s+([a-z]+[A-Z]\w*)\s*\(");
    static readonly Regex PyLowerClass = Rx(@"^\s*class\s+([a-z]\w*)\b");
    static readonly Regex PyImport = Rx(@"^\s*(?:from\s+[\w.]+\s+)?import\s+([^#(]+?)\s*$");
    static readonly Regex PyLambda = Rx(@"^(\s*)(\w+)\s*=\s*lambda\b([^:]*):\s*(.+)$");
    static readonly Regex PyGlobal = Rx(@"^\s*global\s+\w");
    static readonly Regex PyEval = Rx(@"(?<![\w.])(eval|exec)\(");
    static readonly Regex PyConcat = Rx(@"^\s*(\w+)\s*\+=[^#\n]*?([""']|\bstr\()");
    static readonly Regex PyFString = Rx(@"(?<![\w""'])[fF]([""'])(?!\1)([^""'\n{]*)\1");
    static readonly Regex TodoWord = Rx(@"\b(TODO|FIXME|HACK|XXX)\b");

    static int Indent(string line) => line.Length - line.TrimStart().Length;

    /// <summary>The lines of the block a header line (ending in ":") opens: every following line indented deeper.</summary>
    static IEnumerable<int> Block(string[] lines, int header)
    {
        var depth = Indent(lines[header]);
        for (var i = header + 1; i < lines.Length; i++)
        {
            if (lines[i].Trim().Length == 0) continue;
            if (Indent(lines[i]) <= depth) yield break;
            yield return i;
        }
    }

    /// <summary>The nearest line above that this line is nested in (less indented, ends with ":").</summary>
    static string? Enclosing(string[] lines, int line, Func<string, bool>? want = null)
    {
        var depth = Indent(lines[line]);
        for (var i = line - 1; i >= 0 && depth > 0; i--)
        {
            if (lines[i].Trim().Length == 0 || Indent(lines[i]) >= depth) continue;
            depth = Indent(lines[i]);
            if (want is null || want(lines[i].TrimStart())) return lines[i].TrimStart();
            if (want is not null && Regex.IsMatch(lines[i].TrimStart(), @"^(def|class|async\s+def)\b")) return null;
        }
        return null;
    }

    static void Python(string code, string? template, List<Finding> findings, List<string> good)
    {
        var s = new Src(code, "python", findings);
        var lines = s.MaskedLines;
        // Bracket depth at the start of each line: a line inside (...) is an argument list, not a statement.
        var inBrackets = new bool[lines.Length];
        for (int li = 0, depth = 0; li < lines.Length; li++)
        {
            inBrackets[li] = depth > 0;
            foreach (var ch in lines[li]) depth = Math.Max(0, depth + (ch is '(' or '[' or '{' ? 1 : ch is ')' or ']' or '}' ? -1 : 0));
        }

        for (var i = 0; i < lines.Length; i++)
        {
            var line = lines[i];
            var n = i + 1;
            if (line.Trim().Length == 0) continue;

            if (PyExcept.Match(line) is { Success: true } ex)
            {
                var bare = !ex.Groups[2].Success;
                var body = ex.Groups[3].Value.Trim() is { Length: > 0 } inline ? [inline] : Block(lines, i).Select(b => lines[b].Trim()).ToList();
                var original = ex.Groups[3].Value.Trim().Length > 0 ? [s.Lines[i]] : Block(lines, i).Select(b => s.Lines[b]).ToList();
                var explained = original.Any(o => o.Contains('#'));
                if (body.Count > 0 && body.All(b => b is "pass" or "..." or "continue") && !explained)
                    s.AddLine("swallowed-exception", MustFix, n, "The exception is caught and thrown away",
                        "`except: pass` hides every failure, including the ones you did not expect: a typo in a name, a missing key, Ctrl+C. The program carries on with wrong data and nothing in the logs says why. Catch the exception you expect, and at least log it.",
                        "except KeyError as e:   # the failure you expect\n    logging.warning(\"what was being attempted: %s\", e)");
                else if (bare)
                    s.AddLine("bare-except", ShouldFix, n, "A bare `except:` catches everything, even Ctrl+C",
                        "With no exception type this also catches `KeyboardInterrupt` and `SystemExit`, so the program cannot be stopped cleanly, and it catches bugs such as `NameError` that should crash loudly. Name the exceptions you can handle (PEP 8, flake8 E722).",
                        "except (ValueError, KeyError) as e:", "replace");
            }

            foreach (Match x in PyNone.Matches(line))
                s.Add("none-compare", ShouldFix, s.StartOf(n) + x.Index, x.Length, $"`{x.Groups[1].Value} None` should be `{(x.Groups[1].Value == "==" ? "is" : "is not")} None`",
                    "`==` calls the object's `__eq__`, which a class can override (NumPy arrays and pandas objects do, and return an array instead of a bool). `None` is a single object, so the identity test `is None` is the correct and the idiomatic check (PEP 8, flake8 E711).",
                    x.Groups[1].Value == "==" ? "is None" : "is not None", "replace");

            if (PyBool.Match(line) is { Success: true } pb && Regex.IsMatch(line, @"^\s*(if|elif|while|return|assert)\b|\band\b|\bor\b|\bnot\b"))
                s.Add("bool-compare", Nit, s.StartOf(n) + pb.Index + (pb.Length - pb.Value.TrimStart().Length), pb.Value.TrimStart().Length, $"`{pb.Value.Trim()}` on a condition",
                    "A boolean is already a condition: `if done:` and `if not done:` read as plain English, and they also work for any truthy value (PEP 8: \"don't compare boolean values to True or False using ==\").",
                    (pb.Groups[1].Value == "==") == (pb.Groups[2].Value == "True") ? "if done:" : "if not done:");

            if (PyIsLiteral.Match(line) is { Success: true } il)
                s.Add("is-literal", MustFix, s.StartOf(n) + il.Index, il.Length, "`is` compares identity, not value",
                    "`is` asks whether two names point at the very same object. For numbers and strings that happens to be true for small cached values and false for others (`x is 1000` is usually False), so this works in a quick test and fails on real data. Python 3.8+ prints a SyntaxWarning for it. Use `==` for values.",
                    il.Value.StartsWith("is not", StringComparison.Ordinal) ? "!=" : "==");

            if (PyTypeCompare.Match(line) is { Success: true } tc)
                s.Add("type-compare", Nit, s.StartOf(n) + tc.Index, tc.Length, "`type(x) ==` ignores subclasses",
                    "An exact type comparison is False for a subclass (a `bool` is an `int`, an `OrderedDict` is a `dict`), which breaks code the moment someone passes a subtype. `isinstance` is the standard check and accepts a tuple of types.",
                    (tc.Groups[2].Value is "!=" or "is not" ? "not " : "") + $"isinstance({tc.Groups[1].Value}, {tc.Groups[3].Value})", "replace");

            if (PyRangeLen.Match(line) is { Success: true } rl)
            {
                var (index, coll) = (Regex.Escape(rl.Groups[2].Value), Regex.Escape(rl.Groups[3].Value));
                var block = string.Join("\n", Block(lines, i).Select(b => lines[b]));
                var reads = Regex.Matches(block, $@"\b{coll}\[\s*{index}\s*\]").Count;
                var writes = Regex.IsMatch(block, $@"\b{coll}\[\s*{index}\s*\]\s*([+\-*/%|&^]|//|\*\*)?=(?!=)") || Regex.IsMatch(block, $@"\b(del|pop|insert|remove)\b");
                var all = Regex.Matches(block, $@"\b{index}\b").Count;
                var arithmetic = Regex.IsMatch(block, $@"\b{index}\s*[-+]\s*\d|\d\s*[-+]\s*{index}\b|\[\s*{index}\s*:|:\s*{index}\s*\]");
                if (reads > 0 && !writes && !arithmetic)
                    s.AddLine("range-len", Nit, n, $"The index is only there to fetch `{rl.Groups[3].Value}[{rl.Groups[2].Value}]`",
                        "Python loops hand you the elements directly. `range(len(...))` adds an index to keep track of and an indexing step that can be wrong by one; iterating the collection (or `enumerate` when the position is needed too) is shorter and is what reviewers expect.",
                        all == reads ? $"for item in {rl.Groups[3].Value}:" : $"for {rl.Groups[2].Value}, item in enumerate({rl.Groups[3].Value}):", "replace");
            }

            if (PyOpen.Match(line) is { Success: true } op && !Regex.IsMatch(line, @"^\s*(async\s+)?with\b") && !(i > 0 && lines[i - 1].TrimEnd().EndsWith('\\') && lines[i - 1].Contains("with"))
                && !Regex.IsMatch(line, @"^\s*(def|return)\b") && !line.Contains("ExitStack") && !line.Contains("enter_context"))
                s.Add("open-without-with", ShouldFix, s.StartOf(n) + op.Index, Math.Max(5, line.TrimEnd().Length - op.Index), "`open()` without `with`: the file may never be closed",
                    "If anything between `open` and `close` raises, the file stays open: on Windows nobody else can delete or rename it, and written data may never be flushed to disk. `with` closes it on every path, exceptions included.",
                    "with open(path, encoding=\"utf-8\") as f:\n    data = f.read()");

            if (PyImportStar.IsMatch(line))
                s.AddLine("import-star", ShouldFix, n, "`import *` hides where names come from",
                    "A reader (and the linter) can no longer tell which module a name came from, and a new release of that module can silently replace one of your own names. Import the names you use, or the module itself.",
                    Regex.Replace(s.Lines[i].Trim(), @"\*\s*$", "name_one, name_two"));

            if (!inBrackets[i] && PyShadow.Match(line) is { Success: true } sb
                && (line.TrimStart().StartsWith("for ", StringComparison.Ordinal) || Regex.IsMatch(line, $@"^\s*{sb.Groups[1].Value}\s*=(?!=)"))
                && Enclosing(lines, i)?.StartsWith("class", StringComparison.Ordinal) != true)
                s.Add("shadowed-builtin", ShouldFix, s.StartOf(n) + sb.Groups[1].Index, sb.Groups[1].Length, $"`{sb.Groups[1].Value}` is a built-in; this replaces it",
                    $"After this line `{sb.Groups[1].Value}` is your variable, and the built-in `{sb.Groups[1].Value}()` is gone for the rest of the scope. The failure comes later and far away: \"TypeError: '{(sb.Groups[1].Value is "list" or "dict" or "set" or "tuple" or "str" ? sb.Groups[1].Value : "int")}' object is not callable\". Pick a name that says what the value is.",
                    sb.Groups[1].Value switch { "list" => "items", "dict" => "lookup", "str" => "text", "max" => "largest", "min" => "smallest", "sum" => "total", "id" => "item_id", "type" => "kind", "input" => "user_input", "file" => "path", var b => b + "_" }, "replace");

            if (PyCamelDef.Match(line) is { Success: true } cd)
                s.Add("naming-convention", Nit, s.StartOf(n) + cd.Groups[1].Index, cd.Groups[1].Length, $"`{cd.Groups[1].Value}` should be snake_case",
                    "PEP 8 names functions and variables in `lower_case_with_underscores`; `camelCase` marks code as translated from another language, and linters (pylint, ruff N802) flag it.",
                    Regex.Replace(cd.Groups[1].Value, "(?<=[a-z0-9])([A-Z])", m => "_" + m.Value.ToLowerInvariant()).ToLowerInvariant(), "replace");
            if (PyLowerClass.Match(line) is { Success: true } lc)
                s.Add("naming-convention", Nit, s.StartOf(n) + lc.Groups[1].Index, lc.Groups[1].Length, $"Class `{lc.Groups[1].Value}` should be CapWords",
                    "PEP 8 names classes in `CapWords`. A lowercase class looks like a function at every call site.",
                    string.Concat(lc.Groups[1].Value.Split('_', StringSplitOptions.RemoveEmptyEntries).Select(p => char.ToUpperInvariant(p[0]) + p[1..])), "replace");

            if (!inBrackets[i] && PyLambda.Match(line) is { Success: true } la && Enclosing(lines, i)?.StartsWith("class", StringComparison.Ordinal) != true)
                s.AddLine("lambda-assignment", Nit, n, "A lambda with a name is a function without one",
                    "Assigned to a name, a lambda gains nothing over `def` and loses a real name in tracebacks (it shows up as `<lambda>`), a docstring and type hints (PEP 8, flake8 E731).",
                    $"{la.Groups[1].Value}def {la.Groups[2].Value}({la.Groups[3].Value.Trim()}):\n{la.Groups[1].Value}    return {s.Lines[i][la.Groups[4].Index..].Trim()}".TrimStart(), "replace");

            if (PyGlobal.IsMatch(line))
                s.AddLine("global-statement", ShouldFix, n, "`global`: a function that changes module state",
                    "A function that rewrites a module-level variable cannot be understood, tested or reused on its own: its result depends on what ran before it, and two callers interfere with each other. Pass the value in and return the new one, or keep the state in an object.",
                    "def add(total, amount):\n    return total + amount   # the caller keeps the state");

            if (PyEval.Match(line) is { Success: true } ev)
                s.Add("eval", MustFix, s.StartOf(n) + ev.Index, ev.Length, $"`{ev.Groups[1].Value}` runs whatever text it is given",
                    "If any part of that text can come from a user, a file or the network, this is remote code execution: the textbook injection hole. Security review rejects it on sight. Parse the data instead: `int()`, `json.loads`, `ast.literal_eval` for literals, or a dictionary that maps names to functions.",
                    "ast.literal_eval(text)   # literals only, runs no code");

            if (PyConcat.Match(line) is { Success: true } pc && Enclosing(lines, i, h => Regex.IsMatch(h, @"^(for|while)\b")) is not null)
                s.AddLine("string-concat-loop", Nit, n, $"`{pc.Groups[1].Value}` grows by `+=` in a loop",
                    "Strings are immutable, so each `+=` may copy everything built so far: quadratic time on a long input. The idiom is to collect the pieces and join them once, which also makes separators easy.",
                    $"parts = []\nfor ...:\n    parts.append(...)\n{pc.Groups[1].Value} = \"\".join(parts)");

            foreach (Match fs in PyFString.Matches(line))
                s.Add("pointless-fstring", Nit, s.StartOf(n) + fs.Index, fs.Length, "An f-string with no `{}` in it",
                    "The `f` tells a reader to look for `{values}`. With none it is noise, and it usually means a placeholder was planned and forgotten (ruff F541).",
                    s.Code.Substring(s.StartOf(n) + fs.Index + 1, fs.Length - 1), "replace");
        }

        // Mutable default arguments: the signature may span lines.
        foreach (Match def in PyDef.Matches(s.Masked))
        {
            var open = def.Index + def.Length - 1;
            var depth = 0;
            var close = -1;
            for (var i = open; i < s.Masked.Length; i++)
            {
                if (s.Masked[i] is '(' or '[' or '{') depth++;
                else if (s.Masked[i] is ')' or ']' or '}' && --depth == 0) { close = i; break; }
            }
            if (close < 0) continue;
            foreach (Match md in PyMutableDefault.Matches(s.Masked, open + 1))
            {
                if (md.Index >= close) break;
                // Only at the top level of the parameter list (not inside a default such as f(x=[1])).
                var level = s.Masked[(open + 1)..md.Groups[2].Index].Count(ch => ch is '(' or '[' or '{') - s.Masked[(open + 1)..md.Groups[2].Index].Count(ch => ch is ')' or ']' or '}');
                if (level != 0) continue;
                var name = md.Groups[1].Value;
                var empty = md.Groups[2].Value is "[" ? "[]" : md.Groups[2].Value is "{" ? "{}" : md.Groups[2].Value;
                s.Add("mutable-default", MustFix, md.Index, Math.Min(close, md.Index + md.Length + 1) - md.Index, $"The default for `{name}` is created once and shared by every call",
                    $"Default values are evaluated when the function is defined, not when it is called. Every call that leaves `{name}` out gets the same list or dict object, so what one call adds, the next call sees: state leaks between calls (and between requests in a web app). This is the best-known trap in Python; linters flag it as B006.",
                    $"def {def.Groups[1].Value}(..., {name}=None):\n    if {name} is None:\n        {name} = {empty}");
            }
        }

        // Imports nothing uses.
        if (!s.Masked.Contains("__all__"))
        {
            var reported = 0;
            for (var i = 0; i < lines.Length && reported < 3; i++)
            {
                if (PyImport.Match(lines[i]) is not { Success: true } im || lines[i].Contains('*') || Indent(lines[i]) > 0) continue;
                foreach (var part in im.Groups[1].Value.Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries))
                {
                    var bound = Regex.Match(part, @"\bas\s+(\w+)$") is { Success: true } alias ? alias.Groups[1].Value : part.Split('.')[0].Trim();
                    if (!Regex.IsMatch(bound, @"^\w+$") || bound == "annotations") continue;
                    var used = lines.Where((_, k) => k != i).Any(l => Regex.IsMatch(l, $@"\b{Regex.Escape(bound)}\b"))
                        || (template is not null && Regex.IsMatch(template, $@"\b{Regex.Escape(bound)}\b"));   // the step's own harness uses it
                    if (used) continue;
                    s.AddLine("unused-import", Nit, i + 1, $"`{bound}` is imported but never used",
                        "An unused import is clutter, slows start-up a little, and can hide a mistake (the code was meant to use it). `ruff check --fix` and every IDE remove them (F401).");
                    reported++;
                    break;
                }
            }
        }

        foreach (var (start, length) in s.Comments)
            if (TodoWord.IsMatch(code.Substring(start, length)) && s.Count("todo-comment") == 0)
                s.Add("todo-comment", Nit, start, length, "A TODO is still in the finished code",
                    "A TODO in merged code is a promise nobody is tracking. Do it now, or turn it into a ticket and put the ticket number in the comment.");

        bool Has(string rule) => findings.Any(f => f.Rule == rule);
        var m = s.Masked;
        if (Regex.IsMatch(m, @"^\s*(async\s+)?with\b", RegexOptions.Multiline) && !Has("open-without-with"))
            good.Add("Resources are opened with `with`, so they are closed on every path, exceptions included.");
        if (Regex.IsMatch(m, @"def\s+\w+\([^)]*:\s*\w[^)]*\)\s*->"))
            good.Add("Type hints on the function signatures: the editor and mypy can check callers, and the signature documents itself.");
        if (Regex.IsMatch(m, @"[\[{(][^\[\]{}()\n]*\bfor\s+\w+(\s*,\s*\w+)*\s+in\b[^\[\]{}()\n]*[\]})]") && !Has("range-len"))
            good.Add("A comprehension builds the collection in one readable expression instead of a loop with `append`.");
        if (Regex.IsMatch(m, @"\b(enumerate|zip)\(") && !Has("range-len"))
            good.Add("`enumerate` / `zip` instead of index arithmetic: the loop says what it walks.");
        if (Regex.IsMatch(m, @"\bexcept\s+\(?[A-Z]\w+") && !Has("bare-except") && !Has("swallowed-exception"))
            good.Add("Exceptions are caught by type, so unexpected failures still surface.");
        if (Regex.IsMatch(m, @"[fF][""'][^""'\n]*\{") && !Has("pointless-fstring"))
            good.Add("f-strings keep the formatting next to the values.");
    }

    // ---------------------------------------------------------------- TypeScript / JavaScript

    static readonly Regex JsAny = Rx(@":\s*any\b(?!\s*\()|\bas\s+any\b|<any>|\bany\[\]|\bArray<any>|\bPromise<any>|\bRecord<\s*\w+\s*,\s*any\s*>");
    static readonly Regex JsLooseEq = Rx(@"(?<![=!<>])(==|!=)(?!=)");
    static readonly Regex JsVar = Rx(@"(?<![\w$.])var\s+(?=[\w$\[{])");
    static readonly Regex JsAsyncName = Rx(@"\basync\s+function\s*\*?\s*([\w$]+)|\b(?:const|let|var)\s+([\w$]+)\s*(?::[^=\n]+)?=\s*async\b");
    static readonly Regex JsForEachAsync = Rx(@"\.forEach\(\s*async\b");
    static readonly Regex JsPromiseAsync = Rx(@"\bnew\s+Promise\s*(?:<[^>\n]*>)?\s*\(\s*async\b");
    static readonly Regex JsEmptyCatch = Rx(@"\bcatch\s*(\([^)]*\))?\s*\{\s*\}");
    static readonly Regex JsTsIgnore = Rx(@"@ts-(ignore|nocheck)\b");
    static readonly Regex JsNonNull = Rx(@"(?<=[\w$\)\]])!(?=\s*[.;,)\]\[])(?!\s*==)");
    static readonly Regex JsLet = Rx(@"(?<![\w$.])let\s+([\w$]+)\s*(?::[^=;\n]+)?=(?!=)");
    static readonly Regex JsThrowLiteral = Rx(@"\bthrow\s+([""'`]|\d)");
    static readonly Regex JsEval = Rx(@"(?<![\w$.])eval\(|\bnew\s+Function\s*\(");
    static readonly Regex JsInnerHtml = Rx(@"\.(innerHTML|outerHTML)\s*\+?=(?!=)\s*([^;\n]*)");
    static readonly Regex JsDoubleCast = Rx(@"\bas\s+unknown\s+as\b");
    static readonly Regex JsBannedType = Rx(@":\s*(Function|Object)\b(?!\.)");
    static readonly Regex JsIsNaN = Rx(@"(?<![\w$.])isNaN\(");

    static void Script(string code, bool typed, List<Finding> findings, List<string> good)
    {
        var language = typed ? "typescript" : "javascript";
        var s = new Src(code, language, findings);
        var m = s.Masked;
        var lines = s.MaskedLines;

        if (typed)
        {
            foreach (Match x in JsAny.Matches(m))
            {
                if (s.Count("any") >= 3) break;
                s.Add("any", ShouldFix, x.Index, x.Length, "`any` turns the type checker off here",
                    "`any` is contagious: everything that touches this value becomes unchecked too, so a typo in a property name or a missing null check compiles and fails at runtime, which is exactly what TypeScript is there to prevent. Give it its real type; if the shape truly is unknown (parsed JSON, a caught error) use `unknown` and narrow it before use.",
                    x.Value.Replace("any", "unknown") + "   // then narrow: typeof, Array.isArray, a type guard, or a schema (zod)");
            }
            foreach (var (start, length) in s.Comments)
                if (JsTsIgnore.Match(code, start, length) is { Success: true } ig)
                    s.Add("ts-ignore", ShouldFix, start, length, $"`@ts-{ig.Groups[1].Value}` hides a type error instead of fixing it",
                        "The compiler found a real mismatch on the next line and this silences it, along with any other error that ever appears there. If it must be suppressed, `@ts-expect-error` with a reason is the reviewable form: it fails the build once the error is gone, so it cannot outlive its purpose.",
                        "// @ts-expect-error: <why the types are wrong here, and the ticket to fix them>");
            foreach (Match x in JsNonNull.Matches(m))
            {
                if (s.Count("non-null-assertion") >= 2) break;
                var from = x.Index;
                while (from > 0 && (char.IsLetterOrDigit(m[from - 1]) || m[from - 1] is '_' or '$' or '.' or ')' or ']' or '(' or '[')) from--;
                s.Add("non-null-assertion", Nit, from, x.Index - from + 1, "`!` tells the compiler \"trust me, never null\"",
                    "The non-null assertion is erased at compile time: if the value is null after all, the crash happens here at runtime with no warning. Prefer a check the compiler can follow (`if (!x) throw ...`), optional chaining `?.`, or a default with `??`.",
                    m[from..x.Index] + " ?? defaultValue   // or: if (!value) throw new Error(\"...\")");
            }
            foreach (Match x in JsDoubleCast.Matches(m))
                s.Add("double-cast", ShouldFix, x.Index, x.Length, "`as unknown as` forces a type the compiler rejected",
                    "A direct `as` already refused this conversion because the types do not overlap. Going through `unknown` overrides that judgement, so nothing is checked. If the value really has that shape at runtime, prove it with a type guard or validate it; if not, this is a bug waiting for real data.",
                    "function isUser(value: unknown): value is User {\n  return typeof value === \"object\" && value !== null && \"id\" in value;\n}");
            foreach (Match x in JsBannedType.Matches(m))
                s.Add("banned-type", Nit, x.Index + x.Value.IndexOf(x.Groups[1].Value, StringComparison.Ordinal), x.Groups[1].Length, $"`{x.Groups[1].Value}` as a type accepts almost anything",
                    x.Groups[1].Value == "Function"
                        ? "`Function` accepts any function and says nothing about its parameters or result, so calls through it are unchecked. Write the signature."
                        : "`Object` accepts every non-null value, including strings and numbers. Describe the shape you expect, or use `Record<string, unknown>` / `unknown`.",
                    x.Groups[1].Value == "Function" ? "(value: string) => void" : "Record<string, unknown>", "replace");
        }

        foreach (Match x in JsLooseEq.Matches(m))
        {
            if (s.Count("loose-equality") >= 3) break;
            // `x == null` is the one accepted use: it matches both null and undefined.
            var after = m[(x.Index + x.Length)..].TrimStart();
            var before = m[..x.Index].TrimEnd();
            if (Regex.IsMatch(after, @"^(null|undefined)\b") || before.EndsWith("null", StringComparison.Ordinal)) continue;
            s.Add("loose-equality", ShouldFix, x.Index, x.Length, $"`{x.Value}` converts types before comparing",
                "`==` coerces: `0 == \"\"`, `\"1\" == 1` and `null == undefined` are all true. A comparison that passes for the wrong reason is a bug that survives review. `===` compares value and type; every lint preset (eslint `eqeqeq`) requires it.",
                x.Value + "=", "replace");
        }

        foreach (Match x in JsVar.Matches(m))
        {
            if (s.Count("var") >= 3) break;
            s.Add("var", ShouldFix, x.Index, 3, "`var` is function-scoped and hoisted",
                "A `var` declared inside an `if` or a loop is visible in the whole function, can be read before it is assigned (as `undefined`), and is shared by every iteration of a loop, which breaks closures. `const` and `let` are block-scoped and have replaced it since ES2015; lint presets ban `var`.",
                "const", "replace");
        }

        var asyncNames = JsAsyncName.Matches(m).Select(x => x.Groups[1].Success ? x.Groups[1].Value : x.Groups[2].Value).Where(n => n.Length > 0).Distinct().ToList();
        for (var i = 0; i < lines.Length; i++)
        {
            var line = lines[i].Trim();
            foreach (var name in asyncNames)
            {
                if (!Regex.IsMatch(line, $@"^{Regex.Escape(name)}\s*\(.*\)\s*;?$") || line.Contains(".then(") || line.Contains(".catch(") || line.Contains(".finally(")) continue;
                var nextLine = lines.Skip(i + 1).Select(l => l.Trim()).FirstOrDefault(l => l.Length > 0) ?? "";
                var prevLine = lines.Take(i).Select(l => l.Trim()).LastOrDefault(l => l.Length > 0) ?? "";
                if (nextLine.StartsWith('.') || Regex.IsMatch(prevLine, @"(=|\(|,|=>|\breturn|\bawait|\bvoid|\[|&&|\|\||\?|:)$")) continue;
                s.AddLine("unawaited-promise", ShouldFix, i + 1, $"`{name}()` returns a promise that nobody waits for",
                    $"`{name}` is async: this line starts it and moves on. The code after it runs before the work is done, and if it rejects, the error is an unhandled rejection (in Node that ends the process). Await it, or if it really is fire-and-forget, say so and handle the failure.",
                    "await " + s.Lines[i].Trim().TrimEnd(';') + ";   // or: void " + name + "(...).catch(reportError)", "replace");
            }
        }

        foreach (Match x in JsForEachAsync.Matches(m))
            s.Add("foreach-async", ShouldFix, x.Index, x.Length, "`forEach` does not wait for an async callback",
                "`forEach` ignores what the callback returns, so every promise is dropped: the loop \"finishes\" at once, the code after it runs before any of the work is done, and failures become unhandled rejections. Use `for...of` with `await` to run one at a time, or `Promise.all` with `map` to run them together.",
                "for (const item of items) {\n  await handle(item);\n}\n// or, in parallel:\nawait Promise.all(items.map(item => handle(item)));");

        foreach (Match x in JsPromiseAsync.Matches(m))
            s.Add("async-promise-executor", MustFix, x.Index, x.Length, "An async function as the Promise executor",
                "If the async executor throws (or an awaited call inside it rejects), the error is lost: the outer promise never settles and the caller waits forever. An async function already returns a promise, so the wrapper is not needed (eslint `no-async-promise-executor`).",
                "async function load() {\n  const result = await step();   // errors reject the returned promise\n  return result;\n}");

        foreach (Match x in JsEmptyCatch.Matches(m))
        {
            if (code.Substring(x.Index, x.Length) != x.Value) continue;   // a comment inside explains it
            s.Add("empty-catch", MustFix, x.Index, x.Length, "Empty catch: the failure disappears without a trace",
                "When this fails in production nobody will know: no log line, no error, just wrong results later and far from the cause. Handle the error, or at the very least log it. If ignoring it really is right, say why in a comment.",
                "catch (error) {\n  console.error(\"what was being attempted\", error);\n  throw error;   // unless you can really recover here\n}");
        }

        foreach (Match x in JsThrowLiteral.Matches(m))
            s.Add("throw-literal", ShouldFix, x.Index, Math.Min(m.Length - x.Index, Math.Max(x.Length, s.Lines[s.LineOf(x.Index) - 1].Trim().Length)), "Throwing a string instead of an Error",
                "A thrown string has no stack trace, so the log cannot say where it came from, and `catch (e) { e.message }` is `undefined`. Monitoring tools group and report `Error` objects. Throw an `Error` (or a subclass) with the message.",
                "throw new Error(\"what went wrong\");");

        foreach (Match x in JsEval.Matches(m))
            s.Add("eval", MustFix, x.Index, x.Length, "Code built from a string and executed",
                "If any part of that string can come from a user, a URL or a file, this is code injection (XSS in a browser, remote code execution in Node). Security review and Content-Security-Policy both reject it. Parse data with `JSON.parse`, and choose behaviour with a lookup table of functions.",
                "const handlers = { add: (a, b) => a + b };\nhandlers[name]?.(x, y);");

        foreach (Match x in JsInnerHtml.Matches(m))
        {
            var value = x.Groups[2].Value.Trim();
            if (value.Length == 0 || Regex.IsMatch(value, @"^([""'`])\s*\1$") || (Regex.IsMatch(value, @"^([""'`])[^""'`]*\1$") && !value.Contains("${"))) continue;
            s.Add("inner-html", ShouldFix, x.Index + 1, x.Groups[1].Length, $"`{x.Groups[1].Value}` built from values is an XSS risk",
                "Whatever ends up in that string is parsed as HTML. If any piece comes from a user or an API, a value like `<img src=x onerror=...>` runs script in the page: cross-site scripting, the most common web vulnerability. Set text with `textContent`, build elements with `createElement`, or sanitise with a library such as DOMPurify.",
                "element.textContent = value;   // text, never parsed as HTML");
        }

        foreach (Match x in JsIsNaN.Matches(m))
            s.Add("global-isnan", Nit, x.Index, x.Length, "Global `isNaN` converts its argument first",
                "`isNaN(\"abc\")` is true and `isNaN(\"\")` is false, because the argument is coerced to a number before the test. `Number.isNaN` is true only for the actual NaN value.",
                "Number.isNaN(", "replace");

        // let that is never assigned again.
        var reported = 0;
        foreach (Match x in JsLet.Matches(m))
        {
            if (reported >= 3) break;
            var name = x.Groups[1].Value;
            var lineStart = m.LastIndexOf('\n', x.Index) + 1;
            if (Regex.IsMatch(m[lineStart..x.Index], @"\bfor\s*\($")) continue;
            var n = Regex.Escape(name);
            var rest = m[(x.Index + x.Length)..];
            var statementEnd = rest.IndexOfAny([';', '\n']);
            if (statementEnd >= 0 && rest[..statementEnd].Contains(',') && Regex.IsMatch(rest[..statementEnd], @",\s*[\w$]+\s*(=|;|$)")) continue;   // let a = 1, b = 2
            var reassigned = Regex.IsMatch(rest, $@"(?<![\w$.]){n}\s*(=(?![=>])|\+=|-=|\*=|/=|%=|\*\*=|\?\?=|\|\|=|&&=|<<=|>>=|\|=|&=|\^=|\+\+|--)|(\+\+|--)\s*{n}\b|[\[{{,]\s*{n}\s*[,\]}}][^;\n=]*=(?!=)");
            if (reassigned) continue;
            s.Add("prefer-const", Nit, x.Index, 3, $"`{name}` is never reassigned: use `const`",
                "`const` tells the reader this name will not change further down, so they can stop tracking it; `let` promises that it will. Lint presets enforce it (eslint `prefer-const`).",
                "const", "replace");
            reported++;
        }

        foreach (var (start, length) in s.Comments)
            if (TodoWord.IsMatch(code.Substring(start, length)) && s.Count("todo-comment") == 0)
                s.Add("todo-comment", Nit, start, length, "A TODO is still in the finished code",
                    "A TODO in merged code is a promise nobody is tracking. Do it now, or turn it into a ticket and put the ticket number in the comment.");

        bool Has(string rule) => findings.Any(f => f.Rule == rule);
        var consts = Regex.Matches(m, @"(?<![\w$.])const\s").Count;
        var lets = Regex.Matches(m, @"(?<![\w$.])let\s").Count;
        if (consts >= 2 && consts > lets && !Has("var") && !Has("prefer-const"))
            good.Add("`const` by default: a reader knows at a glance which names can change.");
        if (typed && Regex.IsMatch(m, @"\)\s*:\s*[\w<>\[\]|{} ,.]+\s*(=>|\{)") && !Has("any"))
            good.Add("Explicit parameter and return types, and no `any`: the compiler checks every caller.");
        if (Regex.IsMatch(m, @"\bawait\b") && !Has("unawaited-promise") && !Has("foreach-async") && !Has("async-promise-executor"))
            good.Add("Every promise is awaited: nothing runs detached, and failures reach the caller.");
        if (Regex.IsMatch(m, @"===|!==") && !Has("loose-equality"))
            good.Add("Strict equality (`===`) throughout: no surprises from type coercion.");
        if (Regex.IsMatch(m, @"\?\.|\?\?") && !Has("non-null-assertion"))
            good.Add("Optional chaining and `??` handle missing values where they occur.");
    }
}
