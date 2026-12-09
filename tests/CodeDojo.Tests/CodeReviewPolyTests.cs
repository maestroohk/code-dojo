using CodeDojo;

namespace CodeDojo.Tests;

/// <summary>
/// The SQL, Python, TypeScript and JavaScript reviewers (CodeReview.Poly.cs): each rule with code that must trigger
/// it and near-miss code that must not, including the same text inside a string or a comment.
/// </summary>
public class CodeReviewPolyTests
{
    static CodeReview.Review Run(string language, string code, string? starter = null, string? template = null) =>
        CodeReview.Run(null, new CodeReview.Input(language, code, starter, template));

    static string Show(CodeReview.Review r) => string.Join("\n", r.Findings.Select(f => $"  {f.Line}: [{f.Severity}] {f.Rule}: {f.Title} | {f.Snippet}"));

    /// <summary>language, rule, should it fire, the code.</summary>
    public static TheoryData<string, string, bool, string> Cases() => new()
    {
        // ---------------------------------------------------------------- SQL
        { "sql", "update-without-where", true, "UPDATE products SET price = price * 1.1;" },
        { "sql", "update-without-where", true, "DELETE FROM sessions;" },
        { "sql", "update-without-where", false, "UPDATE products SET price = price * 1.1 WHERE category = 'books';" },
        { "sql", "update-without-where", false, "DELETE FROM sessions WHERE expires_at < '2026-01-01';" },
        { "sql", "update-without-where", false, "-- all rows on purpose: yearly price rise\nUPDATE products SET price = price * 1.1;" },
        { "sql", "update-without-where", false, "SELECT 'DELETE FROM sessions' AS example; -- UPDATE t SET a = 1" },
        { "sql", "null-compare", true, "SELECT name FROM users WHERE deleted_at = NULL;" },
        { "sql", "null-compare", true, "SELECT name FROM users WHERE email <> NULL;" },
        { "sql", "null-compare", false, "SELECT name FROM users WHERE deleted_at IS NULL;" },
        { "sql", "null-compare", false, "UPDATE users SET nickname = NULL, bio = NULL WHERE id = 3;" },
        { "sql", "implicit-join", true, "SELECT o.id, c.name FROM orders o, customers c WHERE o.customer_id = c.id;" },
        { "sql", "implicit-join", false, "SELECT o.id, c.name FROM orders o JOIN customers c ON c.id = o.customer_id;" },
        { "sql", "implicit-join", false, "SELECT a, b FROM t WHERE a IN (1, 2) ORDER BY a, b;" },
        { "sql", "implicit-join", false, "SELECT COUNT(*) FROM (SELECT a, b FROM t GROUP BY a, b) AS pairs;" },
        { "sql", "non-sargable", true, "SELECT id FROM users WHERE LOWER(email) = 'ada@example.com';" },
        { "sql", "non-sargable", true, "SELECT id FROM orders WHERE total > 5 AND strftime('%Y', created_at) = '2026';" },
        { "sql", "non-sargable", false, "SELECT id FROM users WHERE email = LOWER('ADA@example.com');" },
        { "sql", "non-sargable", false, "SELECT id FROM orders WHERE created_at >= '2026-01-01' AND created_at < '2027-01-01';" },
        { "sql", "non-sargable", false, "SELECT LOWER(email) FROM users WHERE id = 3;" },
        { "sql", "not-in-subquery", true, "SELECT name FROM customers WHERE id NOT IN (SELECT customer_id FROM orders);" },
        { "sql", "not-in-subquery", false, "SELECT name FROM customers c WHERE NOT EXISTS (SELECT 1 FROM orders o WHERE o.customer_id = c.id);" },
        { "sql", "not-in-subquery", false, "SELECT name FROM customers WHERE id NOT IN (1, 2, 3);" },
        { "sql", "insert-without-columns", true, "INSERT INTO users VALUES (1, 'Ada', 'ada@example.com');" },
        { "sql", "insert-without-columns", false, "INSERT INTO users (id, name, email) VALUES (1, 'Ada', 'ada@example.com');" },
        { "sql", "limit-without-order", true, "SELECT name FROM products LIMIT 5;" },
        { "sql", "limit-without-order", false, "SELECT name FROM products ORDER BY price DESC LIMIT 5;" },
        { "sql", "select-star", true, "SELECT * FROM products WHERE price > 10;" },
        { "sql", "select-star", true, "SELECT o.* FROM orders o JOIN customers c ON c.id = o.customer_id;" },
        { "sql", "select-star", false, "SELECT id, name FROM products WHERE price > 10;" },
        { "sql", "select-star", false, "SELECT COUNT(*) FROM products;" },
        { "sql", "select-star", false, "SELECT name FROM customers c WHERE EXISTS (SELECT * FROM orders o WHERE o.customer_id = c.id);" },
        { "sql", "select-star", false, "SELECT 'SELECT * FROM t' AS text; -- SELECT * FROM t" },
        { "sql", "leading-wildcard", true, "SELECT name FROM products WHERE name LIKE '%phone';" },
        { "sql", "leading-wildcard", false, "SELECT name FROM products WHERE name LIKE 'phone%';" },
        { "sql", "order-by-ordinal", true, "SELECT name, price FROM products ORDER BY 2 DESC;" },
        { "sql", "order-by-ordinal", false, "SELECT name, price FROM products ORDER BY price DESC;" },
        { "sql", "keyword-case", true, "SELECT name\nfrom products\nWHERE price > 10;" },
        { "sql", "keyword-case", false, "SELECT name\nFROM products\nWHERE price > 10;" },
        { "sql", "keyword-case", false, "select name\nfrom products\nwhere price > 10;" },

        // ---------------------------------------------------------------- Python
        { "python", "mutable-default", true, "def add(item, items=[]):\n    items.append(item)\n    return items\n" },
        { "python", "mutable-default", true, "def tally(word, counts: dict[str, int] = {}):\n    counts[word] = counts.get(word, 0) + 1\n    return counts\n" },
        { "python", "mutable-default", false, "def add(item, items=None):\n    if items is None:\n        items = []\n    items.append(item)\n    return items\n" },
        { "python", "mutable-default", false, "def pick(items, default=(), key=sorted([3, 1])[0]):\n    return items or default\n" },
        { "python", "swallowed-exception", true, "try:\n    work()\nexcept:\n    pass\n" },
        { "python", "swallowed-exception", true, "try:\n    work()\nexcept Exception:\n    pass\n" },
        { "python", "swallowed-exception", false, "try:\n    work()\nexcept KeyError:\n    pass\n" },
        { "python", "swallowed-exception", false, "try:\n    work()\nexcept Exception:\n    pass  # best effort: the cache is optional\n" },
        { "python", "swallowed-exception", false, "try:\n    work()\nexcept Exception as e:\n    log(e)\n" },
        { "python", "bare-except", true, "try:\n    work()\nexcept:\n    print('failed')\n" },
        { "python", "bare-except", false, "try:\n    work()\nexcept ValueError:\n    print('failed')\n" },
        { "python", "is-literal", true, "if count is 0:\n    print('none')\n" },
        { "python", "is-literal", true, "if name is not 'ada':\n    print('other')\n" },
        { "python", "is-literal", false, "if value is None or flag is True:\n    print('x')\n" },
        { "python", "is-literal", false, "print('this is 5 words long')  # it is 0\n" },
        { "python", "eval", true, "result = eval(expression)\n" },
        { "python", "eval", false, "result = ast.literal_eval(expression)\nmodel.eval()\n" },
        { "python", "none-compare", true, "if user == None:\n    return\n" },
        { "python", "none-compare", true, "if user != None:\n    greet(user)\n" },
        { "python", "none-compare", false, "if user is None:\n    return\n" },
        { "python", "none-compare", false, "print('x == None is wrong')\n" },
        { "python", "open-without-with", true, "f = open('data.txt')\ndata = f.read()\nf.close()\n" },
        { "python", "open-without-with", true, "data = json.load(open(path))\n" },
        { "python", "open-without-with", false, "with open('data.txt', encoding='utf-8') as f:\n    data = f.read()\n" },
        { "python", "open-without-with", false, "image = Image.open(path)\nwebbrowser.open(url)\n" },
        { "python", "import-star", true, "from math import *\nprint(sqrt(2))\n" },
        { "python", "import-star", false, "from math import sqrt\nprint(sqrt(2))\n" },
        { "python", "shadowed-builtin", true, "list = [1, 2, 3]\nprint(list)\n" },
        { "python", "shadowed-builtin", true, "max = 0\nfor id in ids:\n    max = id\n" },
        { "python", "shadowed-builtin", false, "items = [1, 2, 3]\nlargest = max(items)\nprint(largest)\n" },
        { "python", "shadowed-builtin", false, "parser.add_argument(\n    '--count',\n    type=int,\n    help='how many',\n)\n" },
        { "python", "shadowed-builtin", false, "class Book(Base):\n    id = Column(Integer, primary_key=True)\n" },
        { "python", "shadowed-builtin", false, "if type == 'x' or max == 3:\n    pass\n" },
        { "python", "global-statement", true, "total = 0\ndef add(n):\n    global total\n    total += n\n" },
        { "python", "global-statement", false, "def add(total, n):\n    return total + n\n" },
        { "python", "bool-compare", true, "if done == True:\n    stop()\n" },
        { "python", "bool-compare", true, "while running != False:\n    step()\n" },
        { "python", "bool-compare", false, "if done:\n    stop()\n" },
        { "python", "type-compare", true, "if type(value) == int:\n    print('int')\n" },
        { "python", "type-compare", false, "if isinstance(value, int):\n    print('int')\n" },
        { "python", "range-len", true, "for i in range(len(names)):\n    print(names[i])\n" },
        { "python", "range-len", true, "for i in range(len(names)):\n    print(i, names[i])\n" },
        { "python", "range-len", false, "for name in names:\n    print(name)\n" },
        { "python", "range-len", false, "for i in range(len(names)):\n    names[i] = names[i].upper()\n" },
        { "python", "range-len", false, "for i in range(len(xs) - 1):\n    print(xs[i] + xs[i + 1])\nfor i in range(len(xs)):\n    print(xs[i] - xs[i - 1])\n" },
        { "python", "naming-convention", true, "def addNumbers(a, b):\n    return a + b\n" },
        { "python", "naming-convention", true, "class shopping_cart:\n    pass\n" },
        { "python", "naming-convention", false, "def add_numbers(a, b):\n    return a + b\n\nclass ShoppingCart:\n    def setUp(self):\n        pass\n" },
        { "python", "unused-import", true, "import os\nimport sys\nprint(sys.argv)\n" },
        { "python", "unused-import", true, "from collections import Counter, defaultdict\nprint(Counter('abc'))\n" },
        { "python", "unused-import", false, "import os\nimport numpy as np\nprint(os.getcwd(), np.zeros(2))\n" },
        { "python", "unused-import", false, "import math\nprint(f'{math.pi:.2f}')\n" },
        { "python", "lambda-assignment", true, "double = lambda x: x * 2\nprint(double(2))\n" },
        { "python", "lambda-assignment", false, "names.sort(key=lambda n: n.lower())\n" },
        { "python", "lambda-assignment", false, "df = df.assign(\n    gross=lambda d: d[\"net\"] * 1.2,\n)\n" },
        { "python", "string-concat-loop", true, "out = ''\nfor word in words:\n    out += word + ' '\nprint(out)\n" },
        { "python", "string-concat-loop", false, "out = ' '.join(words)\ntotal = 0\nfor n in numbers:\n    total += n\n" },
        { "python", "pointless-fstring", true, "print(f'hello')\n" },
        { "python", "pointless-fstring", false, "print(f'hello {name}')\nprint('hello')\n" },
        { "python", "todo-comment", true, "# TODO: validate the input\nprint(1)\n" },
        { "python", "todo-comment", false, "print('TODO list')  # prints the list\n" },

        // ---------------------------------------------------------------- TypeScript
        { "typescript", "async-promise-executor", true, "const p = new Promise(async (resolve) => {\n  resolve(await load());\n});\n" },
        { "typescript", "async-promise-executor", false, "const p = new Promise<void>((resolve) => setTimeout(resolve, 10));\n" },
        { "typescript", "empty-catch", true, "try {\n  risky();\n} catch (e) {}\n" },
        { "typescript", "empty-catch", true, "try { risky(); } catch {\n}\n" },
        { "typescript", "empty-catch", false, "try {\n  risky();\n} catch (e) {\n  // the cache is optional\n}\n" },
        { "typescript", "empty-catch", false, "try {\n  risky();\n} catch (e) {\n  console.error(e);\n}\n" },
        { "typescript", "eval", true, "const result = eval(source);\n" },
        { "typescript", "eval", true, "const add = new Function('a', 'b', 'return a + b');\n" },
        { "typescript", "eval", false, "const result = JSON.parse(source);\nmodel.eval();\n" },
        { "typescript", "any", true, "function parse(input: any): number {\n  return Number(input);\n}\n" },
        { "typescript", "any", true, "const data = JSON.parse(text) as any;\nconst rows: any[] = [];\n" },
        { "typescript", "any", false, "function parse(input: unknown): number {\n  return Number(input);\n}\nconst company = 'any';  // any text\n" },
        { "typescript", "loose-equality", true, "if (count == 0) {\n  stop();\n}\n" },
        { "typescript", "loose-equality", true, "if (name != 'ada') {\n  stop();\n}\n" },
        { "typescript", "loose-equality", false, "if (count === 0 || name !== 'ada') {\n  stop();\n}\n" },
        { "typescript", "loose-equality", false, "if (value == null) {\n  return;\n}\nconst arrow = (a: number) => a >= 1 && a <= 2;\n" },
        { "typescript", "loose-equality", false, "const text = 'a == b';  // a == b\nconst re = /a==b/;\n" },
        { "typescript", "var", true, "var total = 0;\n" },
        { "typescript", "var", false, "let total = 0;\ntotal += 1;\nconst variable = 'var x';\n" },
        { "typescript", "unawaited-promise", true, "async function save(): Promise<void> {\n  await write();\n}\n\nfunction run() {\n  save();\n  console.log('saved');\n}\n" },
        { "typescript", "unawaited-promise", false, "async function save(): Promise<void> {\n  await write();\n}\n\nasync function run() {\n  await save();\n  const p = save();\n  await p;\n  save().catch(console.error);\n  return save();\n}\n" },
        { "typescript", "unawaited-promise", false, "function save(): void {\n  write();\n}\nsave();\n" },
        { "typescript", "foreach-async", true, "items.forEach(async (item) => {\n  await save(item);\n});\n" },
        { "typescript", "foreach-async", false, "for (const item of items) {\n  await save(item);\n}\nitems.forEach((item) => console.log(item));\n" },
        { "typescript", "ts-ignore", true, "// @ts-ignore\nconst n: number = 'x';\n" },
        { "typescript", "ts-ignore", false, "// @ts-expect-error: the fixture is deliberately wrong\nconst n: number = 'x';\nconst s = '@ts-ignore';\n" },
        { "typescript", "throw-literal", true, "throw 'not found';\n" },
        { "typescript", "throw-literal", false, "throw new Error('not found');\nthrow error;\n" },
        { "typescript", "inner-html", true, "list.innerHTML = '<li>' + name + '</li>';\n" },
        { "typescript", "inner-html", true, "list.innerHTML += `<li>${name}</li>`;\n" },
        { "typescript", "inner-html", false, "list.innerHTML = '';\nlist.textContent = name;\nlist.innerHTML = '<li>static</li>';\n" },
        { "typescript", "double-cast", true, "const user = input as unknown as User;\n" },
        { "typescript", "double-cast", false, "const user = input as User;\n" },
        { "typescript", "non-null-assertion", true, "const first = items[0]!;\nconst len = user!.name.length;\n" },
        { "typescript", "non-null-assertion", false, "const ok = !done;\nif (a !== b && !items.length) {\n  stop();\n}\nconst len = user?.name.length ?? 0;\n" },
        { "typescript", "prefer-const", true, "let total = 5;\nconsole.log(total);\n" },
        { "typescript", "prefer-const", false, "let total = 5;\ntotal += 1;\nlet count = 0;\ncount++;\nfor (let i = 0; i < 3; i++) {\n  console.log(i);\n}\n" },
        { "typescript", "prefer-const", false, "let a = 1, b = 2;\n[a, b] = [b, a];\nlet later: number;\nlater = 3;\n" },
        { "typescript", "banned-type", true, "function on(event: string, handler: Function): void {\n  handlers.push(handler);\n}\n" },
        { "typescript", "banned-type", false, "function on(event: string, handler: (e: Event) => void): void {\n  handlers.push(handler);\n}\nconst keys = Object.keys(map);\n" },
        { "typescript", "global-isnan", true, "if (isNaN(value)) {\n  stop();\n}\n" },
        { "typescript", "global-isnan", false, "if (Number.isNaN(value)) {\n  stop();\n}\n" },
        { "typescript", "todo-comment", true, "// TODO: handle the empty list\nexport const x = 1;\n" },
        { "typescript", "todo-comment", false, "const label = 'TODO';\n" },

        // ---------------------------------------------------------------- JavaScript: the same rules minus the type ones
        { "javascript", "async-promise-executor", true, "const p = new Promise(async (resolve) => {\n  resolve(await load());\n});\n" },
        { "javascript", "async-promise-executor", false, "const p = new Promise((resolve) => setTimeout(resolve, 10));\n" },
        { "javascript", "empty-catch", true, "try {\n  risky();\n} catch (e) {}\n" },
        { "javascript", "empty-catch", false, "try {\n  risky();\n} catch (e) {\n  console.error(e);\n}\n" },
        { "javascript", "eval", true, "const result = eval(source);\n" },
        { "javascript", "eval", false, "const result = JSON.parse(source);\n" },
        { "javascript", "loose-equality", true, "if (count == 0) stop();\n" },
        { "javascript", "loose-equality", false, "if (count === 0) stop();\n" },
        { "javascript", "var", true, "var total = 0;\n" },
        { "javascript", "var", false, "let total = 0;\ntotal++;\n" },
        { "javascript", "unawaited-promise", true, "const save = async () => {\n  await write();\n};\nfunction run() {\n  save();\n}\n" },
        { "javascript", "unawaited-promise", false, "const save = async () => {\n  await write();\n};\nasync function run() {\n  await save();\n}\n" },
        { "javascript", "foreach-async", true, "items.forEach(async (item) => {\n  await save(item);\n});\n" },
        { "javascript", "foreach-async", false, "await Promise.all(items.map(async (item) => save(item)));\n" },
        { "javascript", "throw-literal", true, "throw 'not found';\n" },
        { "javascript", "throw-literal", false, "throw new Error('not found');\n" },
        { "javascript", "inner-html", true, "list.innerHTML = '<li>' + name + '</li>';\n" },
        { "javascript", "inner-html", false, "list.textContent = name;\n" },
        { "javascript", "prefer-const", true, "let total = 5;\nconsole.log(total);\n" },
        { "javascript", "prefer-const", false, "let total = 5;\ntotal = 6;\n" },
        { "javascript", "global-isnan", true, "if (isNaN(value)) stop();\n" },
        { "javascript", "global-isnan", false, "if (Number.isNaN(value)) stop();\n" },
        { "javascript", "todo-comment", true, "// FIXME: off by one\nconst x = 1;\n" },
        { "javascript", "todo-comment", false, "const x = 1; // counts from one\n" },
        // Type-only rules stay quiet on plain JavaScript.
        { "javascript", "any", false, "const options = { any: true };\nfunction f(a, any) { return any; }\n" },
    };

    [Theory]
    [MemberData(nameof(Cases))]
    public void Rule_fires_only_where_it_should(string language, string rule, bool fires, string code)
    {
        var review = Run(language, code);
        if (fires) Assert.True(review.Findings.Any(f => f.Rule == rule), $"expected {rule} on:\n{code}\ngot:\n{Show(review)}");
        else Assert.False(review.Findings.Any(f => f.Rule == rule), $"{rule} must stay quiet on:\n{code}\ngot:\n{Show(review)}");
    }

    [Fact]
    public void Every_rule_has_a_positive_and_a_negative_case()
    {
        var cases = Cases().Select(c => (Language: (string)c[0], Rule: (string)c[1], Fires: (bool)c[2])).ToList();
        foreach (var rule in CodeReview.Rules.Where(r => r.Language != "csharp"))
        {
            Assert.True(cases.Any(c => c.Language == rule.Language && c.Rule == rule.Id && c.Fires), $"no positive case for {rule.Language} {rule.Id}");
            Assert.True(cases.Any(c => c.Language == rule.Language && c.Rule == rule.Id && !c.Fires), $"no negative case for {rule.Language} {rule.Id}");
        }
        foreach (var language in new[] { "sql", "python", "typescript", "javascript" })
            Assert.True(CodeReview.Rules.Count(r => r.Language == language) >= 8, language);
        // Rule ids are unique per language, and every finding a rule can produce is listed.
        Assert.Empty(CodeReview.Rules.GroupBy(r => (r.Language, r.Id)).Where(g => g.Count() > 1).Select(g => g.Key.ToString()));
        Assert.Empty(cases.Where(c => c.Fires && !CodeReview.Rules.Any(r => r.Language == c.Language && r.Id == c.Rule)).Select(c => c.Rule));
    }

    [Fact]
    public void Findings_point_at_the_line_with_a_snippet_and_a_rewrite()
    {
        var sql = Run("sql", "SELECT name\nFROM users\nWHERE deleted_at = NULL\n  AND LOWER(email) = 'ada@example.com';");
        var nul = Assert.Single(sql.Findings, f => f.Rule == "null-compare");
        Assert.Equal((3, "= NULL", "IS NULL", "replace", CodeReview.MustFix), (nul.Line, nul.Snippet, nul.Suggestion, nul.SuggestionKind, nul.Severity));
        var sarg = Assert.Single(sql.Findings, f => f.Rule == "non-sargable");
        Assert.Equal((4, "LOWER(email)"), (sarg.Line, sarg.Snippet));
        Assert.Equal("changes-requested", sql.Verdict);

        var py = Run("python", "def find(users, name):\n    for i in range(len(users)):\n        if users[i] == None:\n            continue\n    return None\n");
        Assert.Equal("for item in users:", Assert.Single(py.Findings, f => f.Rule == "range-len").Suggestion);
        var none = Assert.Single(py.Findings, f => f.Rule == "none-compare");
        Assert.Equal((3, "== None", "is None"), (none.Line, none.Snippet, none.Suggestion));

        var ts = Run("typescript", "function total(items: any[]): number {\n  let sum = 0;\n  for (const item of items) {\n    if (item.price == undefined) continue;\n    sum += item.price;\n  }\n  return sum;\n}\n");
        Assert.Equal(1, Assert.Single(ts.Findings, f => f.Rule == "any").Line);
        Assert.DoesNotContain(ts.Findings, f => f.Rule is "loose-equality" or "prefer-const");   // == undefined is the null idiom; sum is reassigned
    }

    [Fact]
    public void Reviews_say_what_is_good_in_each_language()
    {
        Assert.Contains(Run("sql", "SELECT c.name, COUNT(*) AS orders\nFROM customers c\nJOIN orders o ON o.customer_id = c.id\nGROUP BY c.name\nORDER BY orders DESC;").Good, g => g.Contains("JOIN ... ON"));
        Assert.Contains(Run("python", "def read(path: str) -> list[str]:\n    with open(path, encoding='utf-8') as f:\n        return [line.strip() for line in f]\n").Good, g => g.Contains("`with`"));
        Assert.Contains(Run("typescript", "const names: string[] = ['a'];\nconst upper = (name: string): string => name.toUpperCase();\nconst all = names.map(upper);\nif (all.length === 1) console.log(all);\n").Good, g => g.Contains("`const` by default"));
        var clean = Run("typescript", "export const add = (a: number, b: number): number => a + b;\n");
        Assert.Equal("approved", clean.Verdict);
        Assert.Empty(clean.Findings);
    }

    [Fact]
    public void A_python_import_the_steps_harness_uses_is_not_unused()
    {
        var code = "import math\n\ndef area(r):\n    return 3.14159 * r * r\n";
        Assert.Contains(Run("python", code).Findings, f => f.Rule == "unused-import");
        Assert.DoesNotContain(Run("python", code, template: "{{CODE}}\nassert math.isclose(area(1), 3.14159)\n").Findings, f => f.Rule == "unused-import");
    }

    [Fact]
    public void Unknown_languages_are_not_reviewed_and_odd_input_never_throws()
    {
        Assert.False(CodeReview.Handles("java"));
        Assert.True(CodeReview.Handles("TS"));
        foreach (var language in new[] { "csharp", "sql", "python", "typescript", "javascript" })
            foreach (var code in new[] { "", "\n\n", "'''", "\"", "/*", "`${", "def f(", "SELECT", "x = [", "f\"{", "/[/" })
                Assert.NotNull(CodeReview.Run(null, new CodeReview.Input(language, code)));
        Assert.Empty(CodeReview.Run(null, new CodeReview.Input("java", "class A {}")).Findings);
    }
}
