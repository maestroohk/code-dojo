#!/usr/bin/env python3
"""kql: a small KQL (Kusto Query Language) interpreter for the dojo's Azure image.

It is NOT the Kusto engine. It runs the part of KQL that the Azure Monitor lessons teach, with the same syntax and
the same result column names, over sample workspace tables (AppRequests, AppDependencies, AppExceptions, AppTraces,
AzureDiagnostics, Heartbeat) generated from a fixed seed. now() is fixed at 2026-11-20 10:00 UTC so answers repeat.

  kql 'AppRequests | where Success == false | summarize count() by Name'
  kql -f query.kql [--csv | --json]
  kql --tables                      list the tables and their columns

Supported: let (scalar and tabular), where, project, project-away, project-rename, extend, summarize ... by,
count, take/limit, top N by, order/sort by (asc|desc, default desc), distinct, join (kind=innerunique, inner,
leftouter, leftanti, leftsemi; on col or $left.a == $right.b), union, getschema, render (ignored: the portal draws
it). Expressions: == != < <= > >= =~ !~ and or not(), + - * / %, contains, !contains, contains_cs, has, !has,
startswith, endswith, in, !in, in~, between (a .. b), matches regex. Functions: ago now bin floor datetime
timespan tostring toint tolong todouble toreal tobool todatetime strlen tolower toupper strcat substring extract
iff iif case isempty isnotempty isnull isnotnull round abs startofday startofhour split. Aggregates: count countif
sum sumif avg avgif min max dcount percentile make_set make_list arg_max arg_min any take_any.
Extra tables: every NAME.jsonl in $KQL_DATA (default /opt/dojo/kql) is loaded as table NAME.
"""
import datetime as dt
import json
import math
import os
import random
import re
import sys

UTC = dt.timezone.utc
NOW = dt.datetime(2026, 11, 20, 10, 0, 0, tzinfo=UTC)


class KqlError(Exception):
    pass


# ---------------------------------------------------------------- sample data

def _sample_tables():
    rnd = random.Random(20261120)
    T = {}
    start = NOW - dt.timedelta(hours=4)
    ops = [("GET /", 0.18, 25), ("GET /products", 0.32, 60), ("GET /products/{id}", 0.22, 45),
           ("POST /orders", 0.14, 140), ("GET /health", 0.14, 3)]
    req, dep, exc, tr = [], [], [], []
    t = start
    n = 0
    incident = (NOW - dt.timedelta(minutes=40), NOW - dt.timedelta(minutes=20))   # 09:20 to 09:40
    while t < NOW:
        t += dt.timedelta(seconds=rnd.randint(5, 16))
        if t >= NOW:
            break
        n += 1
        r = rnd.random()
        acc = 0
        for name, share, base in ops:
            acc += share
            if r <= acc:
                break
        role = "shop-web" if name in ("GET /", "GET /products/{id}") else "shop-api"
        op_id = "%032x" % rnd.getrandbits(128)
        dur = round(base * (0.6 + rnd.random() * 0.9) + (rnd.random() < 0.03) * rnd.randint(200, 900), 1)
        code, ok = "200", True
        in_incident = incident[0] <= t < incident[1]
        if name == "POST /orders":
            code = "201"
            if in_incident and rnd.random() < 0.7:
                code, ok, dur = "500", False, round(30000 + rnd.random() * 120, 1)
        elif name == "GET /products/{id}" and rnd.random() < 0.06:
            code = "404"
        elif rnd.random() < 0.004:
            code, ok = "503", False
        if name == "GET /health":
            dur = round(1 + rnd.random() * 4, 1)
        url = "https://shop.example.com" + name.split(" ", 1)[1].replace("{id}", str(rnd.randint(1, 60)))
        req.append({"TimeGenerated": t, "AppRoleName": role, "Name": name, "Url": url, "ResultCode": code,
                    "DurationMs": dur, "Success": ok, "OperationId": op_id, "ClientIP": "203.0.113.%d" % rnd.randint(1, 254),
                    "ClientCountryOrRegion": rnd.choice(["Netherlands", "Germany", "United Kingdom", "France", "Netherlands"])})
        if name in ("POST /orders", "GET /products"):
            failed = not ok
            ddur = round(dur - 2, 1) if failed else round(dur * 0.55, 1)
            dep.append({"TimeGenerated": t, "AppRoleName": role, "OperationId": op_id, "DependencyType": "SQL",
                        "Target": "sql-shop-prod.database.windows.net | shopdb", "Name": "shopdb",
                        "DurationMs": ddur, "Success": not failed, "ResultCode": "-2" if failed else "0"})
            if failed:
                exc.append({"TimeGenerated": t, "AppRoleName": role, "OperationId": op_id,
                            "ExceptionType": "Microsoft.Data.SqlClient.SqlException",
                            "OuterMessage": "Execution Timeout Expired. The timeout period elapsed prior to completion of the operation or the server is not responding.",
                            "ProblemId": "Microsoft.Data.SqlClient.SqlException at Shop.Api.Orders.OrderStore+<SaveAsync>d__4.MoveNext",
                            "SeverityLevel": 3})
        if name == "POST /orders" and ok:
            dep.append({"TimeGenerated": t, "AppRoleName": role, "OperationId": op_id, "DependencyType": "Azure Service Bus",
                        "Target": "sb-shop-prod.servicebus.windows.net | orders", "Name": "Send",
                        "DurationMs": round(8 + rnd.random() * 20, 1), "Success": True, "ResultCode": ""})
        if rnd.random() < 0.08:
            tr.append({"TimeGenerated": t, "AppRoleName": role, "OperationId": op_id, "SeverityLevel": 1,
                       "Message": "Handled %s in %s ms" % (name, dur)})
        if code == "404":
            tr.append({"TimeGenerated": t, "AppRoleName": role, "OperationId": op_id, "SeverityLevel": 2,
                       "Message": "Product not found: " + url.rsplit("/", 1)[1]})
    # the connection pool warning just before the incident
    for i in range(6):
        tr.append({"TimeGenerated": incident[0] - dt.timedelta(minutes=3) + dt.timedelta(seconds=30 * i), "AppRoleName": "shop-api",
                   "OperationId": "", "SeverityLevel": 2,
                   "Message": "SqlClient connection pool for shopdb is at 100 of 100 connections"})
    tr.sort(key=lambda r: r["TimeGenerated"])
    T["AppRequests"], T["AppDependencies"], T["AppExceptions"], T["AppTraces"] = req, dep, exc, tr

    # Key Vault audit log (diagnostic setting to the AzureDiagnostics table): the worker's new identity has no role.
    kv = []
    for i in range(96):
        when = start + dt.timedelta(seconds=150 * i + rnd.randint(0, 60))
        worker = i % 3 == 0
        denied = worker and when >= NOW - dt.timedelta(hours=2)
        kv.append({"TimeGenerated": when, "ResourceProvider": "MICROSOFT.KEYVAULT", "Resource": "KV-SHOP-PROD",
                   "Category": "AuditEvent", "OperationName": "SecretGet",
                   "ResultSignature": "Forbidden" if denied else "OK", "httpStatusCode_d": 403 if denied else 200,
                   "ResultDescription": ("Caller is not authorized to perform action on resource." if denied else ""),
                   "requestUri_s": "https://kv-shop-prod.vault.azure.net/secrets/%s?api-version=7.6" % ("ServiceBusConnection" if worker else "PaymentsApiKey"),
                   "identity_claim_xms_mirid_s": "/subscriptions/00000000-0000-0000-0000-000000000000/resourcegroups/rg-shop-prod/providers/Microsoft.%s" % (
                       "ManagedIdentity/userAssignedIdentities/id-shop-worker" if worker else "Web/sites/app-shop-api"),
                   "CallerIPAddress": "10.20.1.%d" % (14 if worker else 5), "DurationMs": rnd.randint(3, 30)})
    T["AzureDiagnostics"] = kv
    hb = []
    for i in range(48):
        for comp in ("vm-build-01", "vm-build-02"):
            if comp == "vm-build-02" and i >= 36:
                continue
            hb.append({"TimeGenerated": start + dt.timedelta(minutes=5 * i), "Computer": comp, "OSType": "Linux", "Category": "Azure Monitor Agent"})
    T["Heartbeat"] = hb
    return T


def _parse_dt(s):
    s = s.strip().replace(" ", "T")
    if s.endswith("Z"):
        s = s[:-1]
    if len(s) == 10:
        s += "T00:00:00"
    try:
        v = dt.datetime.fromisoformat(s)
    except ValueError:
        raise KqlError("cannot parse datetime(%s)" % s)
    return v.replace(tzinfo=UTC) if v.tzinfo is None else v.astimezone(UTC)


_ISO = re.compile(r"^\d{4}-\d{2}-\d{2}T\d{2}:\d{2}(:\d{2}(\.\d+)?)?Z?$")


def load_tables():
    T = _sample_tables()
    d = os.environ.get("KQL_DATA", "/opt/dojo/kql")
    if os.path.isdir(d):
        for f in sorted(os.listdir(d)):
            if f.endswith(".jsonl"):
                rows = []
                with open(os.path.join(d, f), encoding="utf-8") as fh:
                    for line in fh:
                        if line.strip():
                            o = json.loads(line)
                            rows.append({k: (_parse_dt(v) if isinstance(v, str) and _ISO.match(v) else v) for k, v in o.items()})
                T[f[:-6]] = rows
    return T


# ---------------------------------------------------------------- tokens

TOKEN = re.compile(r"""
  (?P<ws>\s+|//[^\n]*)
| (?P<str>@?"(?:[^"\\\n]|\\.)*"|@?'(?:[^'\\\n]|\\.)*')
| (?P<ts>\d+(?:\.\d+)?(?:ms|d|h|m|s)\b)
| (?P<num>\d+(?:\.\d+)?(?:e[+-]?\d+)?)
| (?P<op>==|!=|<=|>=|=~|!~|\.\.|[|(),;=<>+\-*/%\[\].$])
| (?P<bang>!(?=[a-z]))
| (?P<id>[A-Za-z_][A-Za-z0-9_]*)
""", re.X)
DASHED = {"project-away", "project-rename", "project-keep", "project-reorder", "mv-expand", "make-series", "top-nested"}
UNITS = {"ms": dt.timedelta(milliseconds=1), "s": dt.timedelta(seconds=1), "m": dt.timedelta(minutes=1),
         "h": dt.timedelta(hours=1), "d": dt.timedelta(days=1)}


def tokenize(src):
    out, i = [], 0
    while i < len(src):
        if src.startswith("datetime(", i) or src.startswith("timespan(", i):
            j = src.find(")", i)
            if j < 0:
                raise KqlError("missing ) after datetime(")
            kind = "dt" if src.startswith("datetime(", i) else "tspan"
            out.append((kind, src[i + 9:j]))
            i = j + 1
            continue
        m = TOKEN.match(src, i)
        if not m:
            raise KqlError("unexpected character %r at position %d" % (src[i], i))
        i = m.end()
        k = m.lastgroup
        v = m.group(k)
        if k == "ws":
            continue
        if k == "id":
            m2 = re.match(r"-([a-z]+(?:-[a-z]+)?)", src[i:])
            if m2 and (v + "-" + m2.group(1)) in DASHED:
                v += "-" + m2.group(1)
                i += m2.end()
        if k == "bang":
            m2 = re.match(r"[a-z_]+", src[i:])
            out.append(("op", "!" + m2.group(0)))
            i += m2.end()
            continue
        out.append((k, v))
    out.append(("end", None))
    return out


def _ts(text):
    m = re.match(r"(\d+(?:\.\d+)?)(ms|d|h|m|s)$", text)
    return float(m.group(1)) * UNITS[m.group(2)]


def _span_literal(text):
    text = text.strip()
    if re.match(r"^\d+(\.\d+)?(ms|d|h|m|s)$", text):
        return _ts(text)
    m = re.match(r"^(?:(\d+)\.)?(\d+):(\d+)(?::(\d+(?:\.\d+)?))?$", text)
    if not m:
        raise KqlError("cannot parse timespan(%s)" % text)
    return dt.timedelta(days=int(m.group(1) or 0), hours=int(m.group(2)), minutes=int(m.group(3)), seconds=float(m.group(4) or 0))


# ---------------------------------------------------------------- parser

class P:
    def __init__(self, src):
        self.t = tokenize(src)
        self.i = 0

    def peek(self, k=0):
        return self.t[self.i + k]

    def take(self):
        tok = self.t[self.i]
        self.i += 1
        return tok

    def at(self, *vals):
        k, v = self.peek()
        return v in vals and k in ("op", "id")

    def word(self, *vals):
        k, v = self.peek()
        return k == "id" and v.lower() in vals

    def expect(self, val):
        k, v = self.take()
        if v != val:
            raise KqlError("expected %r but found %r" % (val, v if v is not None else "end of query"))

    def ident(self):
        k, v = self.take()
        if k != "id":
            raise KqlError("expected a name but found %r" % v)
        return v

    # ---- statements
    def script(self):
        lets, query = [], None
        while self.peek()[0] != "end":
            if self.word("let"):
                self.take()
                name = self.ident()
                self.expect("=")
                if self.tabular_start():
                    lets.append((name, "table", self.query()))
                else:
                    lets.append((name, "scalar", self.expr()))
            else:
                if query is not None:
                    raise KqlError("only one query per run (separate statements with ;)")
                query = self.query()
            if self.at(";"):
                self.take()
            elif self.peek()[0] != "end":
                raise KqlError("unexpected %r (missing | ?)" % (self.peek()[1],))
        if query is None:
            raise KqlError("no query to run")
        return lets, query

    def tabular_start(self):
        k, v = self.peek()
        return k == "id" and (v in TABLES or v in TAB_LETS or v in ("union", "datatable", "print") or self.peek(1)[1] == "|")

    def query(self):
        k, v = self.peek()
        if k == "op" and v == "(":
            self.take()
            src = self.query()
            self.expect(")")
        elif self.word("union"):
            self.take()
            src = ("union", self.table_list())
        elif self.word("print"):
            self.take()
            src = ("print", self.assignments())
        else:
            src = ("table", self.ident())
        ops = []
        while self.at("|"):
            self.take()
            ops.append(self.operator())
        return ("query", src, ops)

    def table_list(self):
        names = [self.ident()]
        while self.at(","):
            self.take()
            names.append(self.ident())
        return names

    def assignments(self, allow_agg=False):
        items = []
        while True:
            name = None
            if self.peek()[0] == "id" and self.peek(1) == ("op", "="):
                name = self.take()[1]
                self.take()
            items.append((name, self.expr()))
            if not self.at(","):
                return items
            self.take()

    def column_list(self):
        cols = [self.ident()]
        while self.at(","):
            self.take()
            cols.append(self.ident())
        return cols

    def sort_keys(self):
        keys = []
        while True:
            e = self.expr()
            desc = True
            if self.word("asc", "desc"):
                desc = self.take()[1].lower() == "desc"
            if self.word("nulls"):
                self.take()
                self.take()
            keys.append((e, desc))
            if not self.at(","):
                return keys
            self.take()

    def operator(self):
        name = self.ident().lower()
        if name in ("where", "filter"):
            return ("where", self.expr())
        if name == "project":
            return ("project", self.assignments())
        if name == "extend":
            return ("extend", self.assignments())
        if name == "project-away":
            return ("away", self.column_list())
        if name == "project-keep":
            return ("keep", self.column_list())
        if name == "project-rename":
            pairs = []
            for new, e in self.assignments():
                if new is None or e[0] != "col":
                    raise KqlError("project-rename wants NewName = OldName")
                pairs.append((new, e[1]))
            return ("rename", pairs)
        if name == "summarize":
            aggs = [] if self.word("by") else self.assignments()
            by = []
            if self.word("by"):
                self.take()
                by = self.assignments()
            return ("summarize", aggs, by)
        if name == "count":
            return ("count",)
        if name in ("take", "limit"):
            return ("take", self.expr())
        if name == "top":
            n = self.expr()
            if not self.word("by"):
                raise KqlError("top N by Column [asc|desc]")
            self.take()
            return ("sort", self.sort_keys(), n)
        if name in ("order", "sort"):
            if not self.word("by"):
                raise KqlError("%s by Column [asc|desc]" % name)
            self.take()
            return ("sort", self.sort_keys(), None)
        if name == "distinct":
            if self.at("*"):
                self.take()
                return ("distinct", None)
            return ("distinct", self.column_list())
        if name == "join":
            kind = "innerunique"
            while self.peek()[0] == "id" and self.peek(1) == ("op", "="):
                key = self.take()[1].lower()
                self.take()
                val = self.ident().lower()
                if key == "kind":
                    kind = val
            self.expect("(")
            right = self.query()
            self.expect(")")
            if not self.word("on"):
                raise KqlError("join ... on Column")
            self.take()
            keys = []
            while True:
                if self.at("$"):
                    self.take()
                    side = self.ident()
                    self.expect(".")
                    lcol = self.ident()
                    self.expect("==")
                    self.expect("$")
                    self.ident()
                    self.expect(".")
                    rcol = self.ident()
                    keys.append((lcol, rcol) if side == "left" else (rcol, lcol))
                else:
                    c = self.ident()
                    keys.append((c, c))
                if not self.at(","):
                    break
                self.take()
            if kind not in ("innerunique", "inner", "leftouter", "leftanti", "leftsemi", "rightouter", "fullouter", "anti", "leftantisemi"):
                raise KqlError("unknown join kind=%s" % kind)
            return ("join", kind, right, keys)
        if name == "union":
            return ("unionop", self.table_list())
        if name == "getschema":
            return ("getschema",)
        if name == "render":
            while self.peek()[0] != "end" and not self.at("|", ";", ")"):
                self.take()
            return ("render",)
        if name in ("mv-expand", "make-series", "parse", "evaluate", "search", "top-nested", "lookup", "as", "serialize", "sample"):
            raise KqlError("'%s' is real KQL, but this small interpreter does not run it" % name)
        raise KqlError("unknown operator '%s'" % name)

    # ---- expressions (lowest to highest precedence)
    def expr(self):
        return self.or_()

    def or_(self):
        e = self.and_()
        while self.word("or"):
            self.take()
            e = ("or", e, self.and_())
        return e

    def and_(self):
        e = self.cmp()
        while self.word("and"):
            self.take()
            e = ("and", e, self.cmp())
        return e

    STROPS = ("contains", "!contains", "contains_cs", "!contains_cs", "has", "!has", "has_cs", "startswith", "!startswith",
              "endswith", "!endswith", "matches", "in", "!in", "in~", "!in~", "between", "!between", "has_any")

    def cmp(self):
        e = self.add()
        k, v = self.peek()
        if k == "op" and v in ("==", "!=", "<", "<=", ">", ">=", "=~", "!~"):
            self.take()
            return ("bin", v, e, self.add())
        if (k == "id" or k == "op") and v is not None and v.lower() in self.STROPS:
            self.take()
            op = v.lower()
            if op in ("in", "!in", "has_any") and self.at("~"):
                self.take()
                op += "~"
            if op == "matches":
                if not self.word("regex"):
                    raise KqlError("matches regex \"...\"")
                self.take()
                return ("bin", "matches", e, self.add())
            if op in ("in", "!in", "in~", "!in~", "has_any"):
                self.expect("(")
                items = [self.expr()]
                while self.at(","):
                    self.take()
                    items.append(self.expr())
                self.expect(")")
                return ("in", op, e, items)
            if op in ("between", "!between"):
                self.expect("(")
                lo = self.add()
                self.expect("..")
                hi = self.add()
                self.expect(")")
                return ("between", op, e, lo, hi)
            return ("bin", op, e, self.add())
        return e

    def add(self):
        e = self.mul()
        while self.at("+", "-"):
            op = self.take()[1]
            e = ("arith", op, e, self.mul())
        return e

    def mul(self):
        e = self.unary()
        while self.at("*", "/", "%"):
            op = self.take()[1]
            e = ("arith", op, e, self.unary())
        return e

    def unary(self):
        if self.at("-"):
            self.take()
            return ("neg", self.unary())
        return self.atom()

    def atom(self):
        k, v = self.take()
        if k == "str":
            raw = v.startswith("@")
            body = v[2:-1] if raw else v[1:-1]
            return ("lit", body if raw else re.sub(r"\\(.)", lambda m: {"n": "\n", "t": "\t"}.get(m.group(1), m.group(1)), body))
        if k == "num":
            return ("lit", float(v) if ("." in v or "e" in v) else int(v))
        if k == "ts":
            return ("lit", _ts(v))
        if k == "dt":
            return ("lit", _parse_dt(v))
        if k == "tspan":
            return ("lit", _span_literal(v))
        if k == "op" and v == "(":
            e = self.expr()
            self.expect(")")
            return e
        if k == "op" and v == "*":
            return ("star",)
        if k == "id":
            if v in ("true", "false"):
                return ("lit", v == "true")
            if v == "not" and self.at("("):
                self.take()
                e = self.expr()
                self.expect(")")
                return ("not", e)
            if self.at("("):
                self.take()
                args = []
                if not self.at(")"):
                    args.append(self.expr())
                    while self.at(","):
                        self.take()
                        args.append(self.expr())
                self.expect(")")
                return ("call", v, args)
            if self.at("["):
                self.take()
                idx = self.expr()
                self.expect("]")
                return ("index", ("col", v), idx)
            return ("col", v)
        raise KqlError("unexpected %r" % (v if v is not None else "end of query"))


# ---------------------------------------------------------------- evaluation

def type_name(v):
    if v is None:
        return "null"
    if isinstance(v, bool):
        return "bool"
    if isinstance(v, int):
        return "long"
    if isinstance(v, float):
        return "real"
    if isinstance(v, str):
        return "string"
    if isinstance(v, dt.datetime):
        return "datetime"
    if isinstance(v, dt.timedelta):
        return "timespan"
    if isinstance(v, list):
        return "dynamic"
    return "dynamic"


def _num(v):
    return isinstance(v, (int, float)) and not isinstance(v, bool)


def _comparable(a, b, op):
    if a is None or b is None:
        return False
    ta, tb = type_name(a), type_name(b)
    if ta == tb or (_num(a) and _num(b)):
        return True
    raise KqlError("cannot compare %s and %s with %s (convert one side, for example toint() or tostring())" % (ta, tb, op))


def _has(hay, term, cs=False):
    if hay is None:
        return False
    h, t = (str(hay), str(term)) if cs else (str(hay).lower(), str(term).lower())
    return re.search(r"(?<![A-Za-z0-9])" + re.escape(t) + r"(?![A-Za-z0-9])", h) is not None


def to_str(v):
    if v is None:
        return ""
    if isinstance(v, bool):
        return "true" if v else "false"
    if isinstance(v, float):
        if math.isfinite(v) and v == int(v) and abs(v) < 1e15:
            return str(int(v))
        return ("%.6f" % v).rstrip("0").rstrip(".")
    if isinstance(v, dt.datetime):
        s = v.astimezone(UTC).strftime("%Y-%m-%dT%H:%M:%S")
        if v.microsecond:
            s += (".%06d" % v.microsecond).rstrip("0")
        return s + "Z"
    if isinstance(v, dt.timedelta):
        tot = v.total_seconds()
        sign = "-" if tot < 0 else ""
        tot = abs(tot)
        d, rem = divmod(tot, 86400)
        h, rem = divmod(rem, 3600)
        m, s = divmod(rem, 60)
        frac = ("%.7f" % (s - int(s)))[1:].rstrip("0").rstrip(".") if s != int(s) else ""
        return "%s%s%02d:%02d:%02d%s" % (sign, ("%d." % d) if d else "", h, m, int(s), frac)
    if isinstance(v, list):
        return json.dumps([to_json(x) for x in v])
    return str(v)


def to_json(v):
    if isinstance(v, (dt.datetime, dt.timedelta)):
        return to_str(v)
    if isinstance(v, list):
        return [to_json(x) for x in v]
    return v


def _bin(v, size):
    if v is None:
        return None
    if isinstance(v, dt.datetime):
        if not isinstance(size, dt.timedelta):
            raise KqlError("bin(datetime, timespan): the size must be a timespan like 5m")
        epoch = dt.datetime(1970, 1, 1, tzinfo=UTC)
        n = (v - epoch) // size
        return epoch + n * size
    if isinstance(v, dt.timedelta):
        return (v // size) * size
    if _num(v):
        r = math.floor(v / size) * size
        return int(r) if isinstance(v, int) and isinstance(size, int) else float(r)
    raise KqlError("bin() needs a number, datetime or timespan")


def _toint(v):
    try:
        if v is None or v == "":
            return None
        return int(float(v)) if not isinstance(v, bool) else int(v)
    except (TypeError, ValueError):
        return None


def _todouble(v):
    try:
        return None if v is None or v == "" else float(v)
    except (TypeError, ValueError):
        return None


SCALAR = {
    "now": lambda: NOW,
    "ago": lambda s: NOW - s,
    "bin": _bin,
    "floor": _bin,
    "tostring": to_str,
    "toint": _toint,
    "tolong": _toint,
    "todouble": _todouble,
    "toreal": _todouble,
    "tobool": lambda v: None if v is None else (v if isinstance(v, bool) else str(v).lower() in ("true", "1")),
    "todatetime": lambda v: v if isinstance(v, dt.datetime) else (_parse_dt(v) if v else None),
    "totimespan": lambda v: v if isinstance(v, dt.timedelta) else _span_literal(str(v)),
    "strlen": lambda s: None if s is None else len(str(s)),
    "tolower": lambda s: None if s is None else str(s).lower(),
    "toupper": lambda s: None if s is None else str(s).upper(),
    "strcat": lambda *a: "".join(to_str(x) for x in a),
    "substring": lambda s, i, n=None: "" if s is None else (str(s)[i:] if n is None else str(s)[i:i + n]),
    "isempty": lambda v: v is None or v == "",
    "isnotempty": lambda v: not (v is None or v == ""),
    "isnull": lambda v: v is None,
    "isnotnull": lambda v: v is not None,
    "round": lambda v, n=0: None if v is None else round(v, n),
    "abs": lambda v: None if v is None else abs(v),
    "startofday": lambda d: d.replace(hour=0, minute=0, second=0, microsecond=0),
    "startofhour": lambda d: d.replace(minute=0, second=0, microsecond=0),
    "split": lambda s, sep: [] if s is None else str(s).split(sep),
    "extract": lambda rx, g, s: (lambda m: m.group(g) if m else "")(re.search(rx, s or "")),
    "iff": lambda c, a, b: a if c else b,
    "iif": lambda c, a, b: a if c else b,
    "datetime_diff": None,
}
AGGS = {"count", "countif", "sum", "sumif", "avg", "avgif", "min", "max", "dcount", "percentile", "make_set", "make_list",
        "arg_max", "arg_min", "any", "take_any", "dcountif", "minif", "maxif", "stdev", "variance"}


class Ev:
    def __init__(self, tables, lets):
        self.tables = tables
        self.scalars = {}
        self.tablets = {}
        for name, kind, node in lets:
            if kind == "table":
                self.tablets[name] = self.run(node)
            else:
                self.scalars[name] = self.val(node, {})

    def val(self, e, row):
        k = e[0]
        if k == "lit":
            return e[1]
        if k == "col":
            if e[1] in row:
                return row[e[1]]
            if e[1] in self.scalars:
                return self.scalars[e[1]]
            raise KqlError("there is no column or variable named '%s'%s" % (e[1], _did_you_mean(e[1], list(row) + list(self.scalars))))
        if k == "and":
            return bool(self.val(e[1], row)) and bool(self.val(e[2], row))
        if k == "or":
            return bool(self.val(e[1], row)) or bool(self.val(e[2], row))
        if k == "not":
            return not self.val(e[1], row)
        if k == "neg":
            v = self.val(e[1], row)
            return None if v is None else -v
        if k == "index":
            base, idx = self.val(e[1], row), self.val(e[2], row)
            try:
                return base[idx]
            except (TypeError, IndexError, KeyError):
                return None
        if k == "arith":
            a, b = self.val(e[2], row), self.val(e[3], row)
            if a is None or b is None:
                return None
            op = e[1]
            try:
                if op == "+":
                    return a + b
                if op == "-":
                    return a - b
                if op == "*":
                    return a * b
                if op == "/":
                    if isinstance(a, dt.timedelta) and isinstance(b, dt.timedelta):
                        return a / b
                    if isinstance(a, int) and isinstance(b, int) and not isinstance(a, bool):
                        return int(a / b) if b else None
                    return a / b if b else None
                if op == "%":
                    return a % b
            except TypeError:
                raise KqlError("cannot apply %s to %s and %s" % (op, type_name(a), type_name(b)))
        if k == "bin":
            op, a, b = e[1], self.val(e[2], row), self.val(e[3], row)
            if op in ("==", "!=", "<", "<=", ">", ">="):
                if a is None or b is None:
                    return False
                _comparable(a, b, op)
                return {"==": a == b, "!=": a != b, "<": a < b, "<=": a <= b, ">": a > b, ">=": a >= b}[op]
            sa, sb = to_str(a), to_str(b)
            if op == "=~":
                return a is not None and sa.lower() == sb.lower()
            if op == "!~":
                return a is None or sa.lower() != sb.lower()
            if op == "contains":
                return sb.lower() in sa.lower()
            if op == "!contains":
                return sb.lower() not in sa.lower()
            if op == "contains_cs":
                return sb in sa
            if op == "!contains_cs":
                return sb not in sa
            if op == "has":
                return _has(a, b)
            if op == "!has":
                return not _has(a, b)
            if op == "has_cs":
                return _has(a, b, True)
            if op == "startswith":
                return sa.lower().startswith(sb.lower())
            if op == "!startswith":
                return not sa.lower().startswith(sb.lower())
            if op == "endswith":
                return sa.lower().endswith(sb.lower())
            if op == "!endswith":
                return not sa.lower().endswith(sb.lower())
            if op == "matches":
                return re.search(sb, sa) is not None
        if k == "in":
            op, a = e[1], self.val(e[2], row)
            items = [self.val(x, row) for x in e[3]]
            if op == "has_any":
                return any(_has(a, x) for x in items)
            if op.endswith("~"):
                found = to_str(a).lower() in [to_str(x).lower() for x in items]
            else:
                for x in items:
                    if a is not None and x is not None:
                        _comparable(a, x, "in")
                found = a in items
            return found if not op.startswith("!") else not found
        if k == "between":
            a, lo, hi = self.val(e[2], row), self.val(e[3], row), self.val(e[4], row)
            if a is None:
                return False
            _comparable(a, lo, "between")
            r = lo <= a <= hi
            return r if e[1] == "between" else not r
        if k == "call":
            name = e[1]
            if name in AGGS:
                raise KqlError("%s() is an aggregation: use it inside summarize" % name)
            if name == "case":
                args = e[2]
                for i in range(0, len(args) - 1, 2):
                    if self.val(args[i], row):
                        return self.val(args[i + 1], row)
                return self.val(args[-1], row)
            f = SCALAR.get(name)
            if f is None:
                raise KqlError("unknown function %s()" % name)
            try:
                return f(*[self.val(a, row) for a in e[2]])
            except TypeError as ex:
                raise KqlError("%s(): %s" % (name, ex))
        if k == "star":
            raise KqlError("* only works inside arg_max(), arg_min() or distinct")
        raise KqlError("cannot evaluate %r" % (k,))

    # ---- tabular
    def run(self, q):
        _, src, ops = q
        rows = self.source(src)
        for op in ops:
            rows = self.apply(op, rows)
        return rows

    def table(self, name):
        if name in self.tablets:
            return self.tablets[name]
        if name in self.tables:
            return self.tables[name]
        raise KqlError("there is no table named '%s'%s" % (name, _did_you_mean(name, list(self.tables) + list(self.tablets))))

    def source(self, src):
        if src[0] == "query":
            return self.run(src)
        if src[0] == "union":
            out = []
            for n in src[1]:
                out += self.table(n)
            return out
        if src[0] == "print":
            row = {}
            for i, (name, e) in enumerate(src[1]):
                row[name or "print_%d" % i] = self.val(e, {})
            return [row]
        return list(self.table(src[1]))

    def apply(self, op, rows):
        k = op[0]
        if k == "where":
            return [r for r in rows if self.val(op[1], r) is True]
        if k in ("project", "extend"):
            out = []
            for r in rows:
                n = {} if k == "project" else dict(r)
                for i, (name, e) in enumerate(op[1]):
                    if name is None:
                        name = e[1] if e[0] == "col" else _auto_name(e, i)
                    n[name] = self.val(e, {**r, **n} if k == "extend" else r)
                out.append(n)
            if not rows and k == "project":
                return []
            return out
        if k == "away":
            for r in rows[:1]:
                for c in op[1]:
                    if c not in r:
                        raise KqlError("project-away: there is no column '%s'" % c)
            return [{c: v for c, v in r.items() if c not in op[1]} for r in rows]
        if k == "keep":
            return [{c: v for c, v in r.items() if c in op[1]} for r in rows]
        if k == "rename":
            out = []
            for r in rows:
                n = dict(r)
                for new, old in op[1]:
                    if old not in n:
                        raise KqlError("project-rename: there is no column '%s'" % old)
                    n = {(new if c == old else c): v for c, v in n.items()}
                out.append(n)
            return out
        if k == "count":
            return [{"Count": len(rows)}]
        if k == "take":
            n = self.val(op[1], {})
            return rows[:int(n)]
        if k == "sort":
            out = list(rows)
            for e, desc in reversed(op[1]):
                def key(r, e=e):
                    v = self.val(e, r)
                    return (v is None, v if v is not None else 0)
                nn = [r for r in out if self.val(e, r) is None]
                vv = [r for r in out if self.val(e, r) is not None]
                vv.sort(key=lambda r: self.val(e, r), reverse=desc)
                out = vv + nn if desc else nn + vv
            if op[2] is not None:
                out = out[:int(self.val(op[2], {}))]
            return out
        if k == "distinct":
            seen, out = set(), []
            for r in rows:
                n = dict(r) if op[1] is None else {c: r.get(c) for c in op[1]}
                key = tuple(to_str(v) for v in n.values())
                if key not in seen:
                    seen.add(key)
                    out.append(n)
            return out
        if k == "summarize":
            return self.summarize(op[1], op[2], rows)
        if k == "join":
            return self.join(op[1], self.run(op[2]), op[3], rows)
        if k == "unionop":
            out = list(rows)
            for n in op[1]:
                out += self.table(n)
            return out
        if k == "getschema":
            cols = list(rows[0]) if rows else []
            return [{"ColumnName": c, "ColumnOrdinal": i, "DataType": "System." + {"string": "String", "long": "Int64", "real": "Double", "bool": "Boolean",
                     "datetime": "DateTime", "timespan": "TimeSpan"}.get(type_name(rows[0][c]), "Object"), "ColumnType": type_name(rows[0][c])}
                    for i, c in enumerate(cols)]
        if k == "render":
            sys.stderr.write("(render draws a chart in the portal; here the table is shown)\n")
            return rows
        raise KqlError("cannot run %s" % k)

    def summarize(self, aggs, by, rows):
        keys = []
        for i, (name, e) in enumerate(by):
            if name is None:
                if e[0] == "col":
                    name = e[1]
                elif e[0] == "call" and e[1] in ("bin", "floor") and e[2] and e[2][0][0] == "col":
                    name = e[2][0][1]
                else:
                    name = _auto_name(e, i)
            keys.append((name, e))
        groups = {}
        order = []
        for r in rows:
            kv = tuple(self.val(e, r) for _, e in keys)
            hk = tuple(to_str(x) + "\x00" + type_name(x) for x in kv)
            if hk not in groups:
                groups[hk] = (kv, [])
                order.append(hk)
            groups[hk][1].append(r)
        if not keys and not order:
            groups[()] = ((), [])
            order.append(())
        out = []
        for hk in order:
            kv, grp = groups[hk]
            row = {name: v for (name, _), v in zip(keys, kv)}
            for i, (name, e) in enumerate(aggs):
                if e[0] != "call" or e[1] not in AGGS:
                    raise KqlError("summarize needs aggregations like count(), avg(x) or percentile(x, 95)")
                res = self.agg(e, grp)
                if isinstance(res, dict):
                    row.update(res)
                else:
                    row[name or _agg_name(e)] = res
            out.append(row)
        return out

    def agg(self, e, grp):
        f, args = e[1], e[2]
        vals = lambda a: [v for v in (self.val(a, r) for r in grp) if v is not None]
        if f == "count":
            return len(grp)
        if f == "countif":
            return sum(1 for r in grp if self.val(args[0], r) is True)
        if f in ("sum", "avg", "min", "max", "stdev", "variance"):
            v = vals(args[0])
            if not v:
                return None if f != "sum" else 0
            if f == "sum":
                return sum(v[1:], v[0])
            if f == "avg":
                return sum(float(x) for x in v) / len(v)
            if f == "min":
                return min(v)
            if f == "max":
                return max(v)
            m = sum(v) / len(v)
            var = sum((x - m) ** 2 for x in v) / (len(v) - 1) if len(v) > 1 else 0.0
            return var if f == "variance" else math.sqrt(var)
        if f in ("sumif", "avgif", "minif", "maxif"):
            v = [self.val(args[0], r) for r in grp if self.val(args[1], r) is True]
            v = [x for x in v if x is not None]
            if not v:
                return 0 if f == "sumif" else None
            return {"sumif": sum(v), "avgif": sum(v) / len(v), "minif": min(v), "maxif": max(v)}[f]
        if f == "dcount":
            return len({to_str(x) for x in vals(args[0])})
        if f == "dcountif":
            return len({to_str(self.val(args[0], r)) for r in grp if self.val(args[1], r) is True})
        if f == "percentile":
            v = sorted(vals(args[0]))
            p = self.val(args[1], {})
            if not v:
                return None
            idx = max(0, min(len(v) - 1, math.ceil(p / 100 * len(v)) - 1))
            return v[idx]
        if f in ("make_set", "make_list"):
            out = []
            for x in vals(args[0]):
                if f == "make_list" or x not in out:
                    out.append(x)
            return out
        if f in ("any", "take_any"):
            if not grp:
                return None
            return self.val(args[0], grp[0])
        if f in ("arg_max", "arg_min"):
            best = None
            for r in grp:
                v = self.val(args[0], r)
                if v is None:
                    continue
                if best is None or (v > best[0] if f == "arg_max" else v < best[0]):
                    best = (v, r)
            target = args[0][1] if args[0][0] == "col" else "%s_0" % f
            res = {target: best[0] if best else None}
            for a in args[1:]:
                if a[0] == "star":
                    if best:
                        for c, v in best[1].items():
                            if c not in res:
                                res[c] = v
                else:
                    res[a[1] if a[0] == "col" else _auto_name(a, 0)] = self.val(a, best[1]) if best else None
            return res
        raise KqlError("unknown aggregation %s()" % f)

    def join(self, kind, right, keys, left):
        if kind in ("anti", "leftantisemi"):
            kind = "leftanti"
        lk = lambda r: tuple(to_str(r.get(a)) for a, _ in keys)
        rk = lambda r: tuple(to_str(r.get(b)) for _, b in keys)
        for a, b in keys:
            if left and a not in left[0]:
                raise KqlError("join: the left side has no column '%s'" % a)
            if right and b not in right[0]:
                raise KqlError("join: the right side has no column '%s'" % b)
        index = {}
        for r in right:
            index.setdefault(rk(r), []).append(r)
        if kind == "leftanti":
            return [r for r in left if lk(r) not in index]
        if kind == "leftsemi":
            return [r for r in left if lk(r) in index]
        if kind == "innerunique":
            seen, dedup = set(), []
            for r in left:
                if lk(r) not in seen:
                    seen.add(lk(r))
                    dedup.append(r)
            left, kind = dedup, "inner"
        rcols = list(right[0]) if right else []
        out = []
        for l in left:
            matches = index.get(lk(l), [])
            if not matches and kind == "leftouter":
                matches = [None]
            for r in matches:
                row = dict(l)
                for c in rcols:
                    name, n = c, 0
                    while name in row:       # Kusto renames a clashing right-side column Col1, Col2, ...
                        n += 1
                        name = "%s%d" % (c, n)
                    row[name] = None if r is None else r.get(c)
                out.append(row)
        return out


def _did_you_mean(name, options):
    low = {o.lower(): o for o in options}
    if name.lower() in low:
        return " (names are case-sensitive: did you mean '%s'?)" % low[name.lower()]
    close = [o for o in options if o.lower().startswith(name.lower()[:3])]
    return " (did you mean %s?)" % ", ".join("'%s'" % c for c in close[:3]) if close else ""


def _auto_name(e, i):
    if e[0] == "call" and e[2] and e[2][0][0] == "col":
        return "%s_%s" % (e[1], e[2][0][1])
    return "Column%d" % (i + 1)


def _agg_name(e):
    f, args = e[1], e[2]
    if f in ("count", "countif", "dcountif"):
        return f + "_"
    if f == "percentile" and args and args[0][0] == "col":
        p = args[1][1] if len(args) > 1 and args[1][0] == "lit" else 0
        return "percentile_%s_%s" % (args[0][1], to_str(p).replace(".", "_"))
    if args and args[0][0] == "col":
        return "%s_%s" % (f, args[0][1])
    return f + "_"


# ---------------------------------------------------------------- output

def fmt_table(rows):
    if not rows:
        return "(no rows)"
    cols = []
    for r in rows:
        for c in r:
            if c not in cols:
                cols.append(c)
    cells = [[to_str(r.get(c)) for c in cols] for r in rows]
    w = [max(len(c), *(len(x[i]) for x in cells)) for i, c in enumerate(cols)]
    w = [min(x, 60) for x in w]
    cut = lambda s, n: s if len(s) <= n else s[:n - 1] + "…"
    lines = ["  ".join(cut(c, w[i]).ljust(w[i]) for i, c in enumerate(cols)).rstrip(),
             "  ".join("-" * w[i] for i in range(len(cols)))]
    for x in cells:
        lines.append("  ".join(cut(v, w[i]).ljust(w[i]) for i, v in enumerate(x)).rstrip())
    lines.append("(%d row%s)" % (len(rows), "" if len(rows) == 1 else "s"))
    return "\n".join(lines)


def fmt_csv(rows):
    if not rows:
        return ""
    cols = list(rows[0])
    q = lambda s: '"' + s.replace('"', '""') + '"' if any(ch in s for ch in ',"\n') else s
    return "\n".join([",".join(cols)] + [",".join(q(to_str(r.get(c))) for c in cols) for r in rows])


TABLES = {}
TAB_LETS = set()


def run_text(src, tables=None):
    global TABLES
    TABLES = tables if tables is not None else load_tables()
    p = P(src)
    # tabular lets are known before parsing what follows them
    TAB_LETS.clear()
    for m in re.finditer(r"\blet\s+([A-Za-z_]\w*)\s*=\s*\(?\s*([A-Za-z_]\w*)", src):
        if m.group(2) in TABLES or m.group(2) in TAB_LETS or m.group(2) == "union":
            TAB_LETS.add(m.group(1))
    lets, q = p.script()
    return Ev(TABLES, lets).run(q)


def self_test():
    T = load_tables()
    def rows(q):
        return run_text(q, T)
    assert rows("AppRequests | count")[0]["Count"] == len(T["AppRequests"])
    r = rows("AppRequests | where Success == false | summarize count() by Name | order by count_ desc")
    assert r[0]["Name"] == "POST /orders" and "count_" in r[0], r
    r = rows("AppRequests | summarize percentile(DurationMs, 95) by bin(TimeGenerated, 1h)")
    assert "percentile_DurationMs_95" in r[0] and "TimeGenerated" in r[0], r[0]
    assert rows("print x = bin(datetime(2026-11-20 09:47), 15m)")[0]["x"] == dt.datetime(2026, 11, 20, 9, 45, tzinfo=UTC)
    assert rows("print a = ago(1h)")[0]["a"] == NOW - dt.timedelta(hours=1)
    r = rows("AppRequests | where Success == false | join kind=inner (AppDependencies | where Success == false) on OperationId | take 1")
    assert "OperationId1" in r[0] and "DurationMs1" in r[0], list(r[0])
    r = rows("let slow = 1000; AppRequests | where DurationMs > slow | summarize n = count()")
    assert r[0]["n"] > 0
    r = rows("AzureDiagnostics | where ResultSignature == 'Forbidden' | summarize arg_max(TimeGenerated, *) by CallerIPAddress")
    assert len(r) == 1 and r[0]["identity_claim_xms_mirid_s"].endswith("id-shop-worker"), r
    try:
        rows("AppRequests | where ResultCode == 500")
        raise AssertionError("string == long must fail")
    except KqlError:
        pass
    r = rows("AppTraces | where Message has 'pool' | project TimeGenerated, Message | take 2")
    assert len(r) == 2 and list(r[0]) == ["TimeGenerated", "Message"]
    r = rows("AppRequests | top 3 by DurationMs")
    assert r[0]["DurationMs"] >= r[1]["DurationMs"] >= r[2]["DurationMs"]
    r = rows("Heartbeat | summarize LastSeen = max(TimeGenerated) by Computer | where LastSeen < ago(15m)")
    assert [x["Computer"] for x in r] == ["vm-build-02"], r
    print("kql self-test passed")


def main(argv):
    fmt, src, i = "table", None, 0
    while i < len(argv):
        a = argv[i]
        if a in ("-h", "--help"):
            print(__doc__.strip())
            return 0
        if a == "--self-test":
            self_test()
            return 0
        if a == "--tables":
            for name, rows in load_tables().items():
                print("%s (%d rows)" % (name, len(rows)))
                if rows:
                    print("  " + ", ".join("%s:%s" % (c, type_name(v)) for c, v in rows[0].items()))
            return 0
        if a in ("--csv", "--json"):
            fmt = a[2:]
        elif a == "-f":
            i += 1
            with open(argv[i], encoding="utf-8") as fh:
                src = fh.read()
        else:
            src = a if src is None else src + " " + a
        i += 1
    if src is None:
        src = sys.stdin.read()
    if not src.strip():
        print("usage: kql 'Table | where ...'   or   kql -f query.kql   (kql --help)", file=sys.stderr)
        return 2
    try:
        rows = run_text(src)
    except KqlError as e:
        print("Query error: %s" % e, file=sys.stderr)
        return 1
    if fmt == "json":
        print(json.dumps([{k: to_json(v) for k, v in r.items()} for r in rows], indent=1))
    elif fmt == "csv":
        print(fmt_csv(rows))
    else:
        print(fmt_table(rows))
    return 0


if __name__ == "__main__":
    sys.exit(main(sys.argv[1:]))
