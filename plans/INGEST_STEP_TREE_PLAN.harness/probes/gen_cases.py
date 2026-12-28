"""Writes the ingest inputs of cases B to J, one folder per case, beside this file.

Each folder gets tests.ndjson (start/step/assertion/end records), interactions.ndjson (each call a Request and a
Response 50 ms later, plus any capture step records), expected.json (what a correct step tree gives each call and
which tree it lists) and variants.json (the ingest flag sets the runner tries). The wire format is gen.py's
(CALLS_UNDER_THEIR_STEP_PLAN.harness/probes-ingest/gen.py), which case A runs unchanged.

What "correct" means in expected.json:
  * the tree follows `level`: a level-n step is the child of the nearest earlier step of a lower level;
  * a step's window is [timestamp, timestamp + durationMs), so a step starting at t owns t; a step with no
    durationMs lasts until the next step at its level or above starts;
  * a call belongs to the deepest step whose window holds its request's timestamp; outside every step it has no
    step (null); background steps are b0, b1, ...;
  * where two siblings' windows overlap, the deepest step holding the call unambiguously (their parent), though
    either sibling is defensible; two top-level steps that overlap share no parent, so null.
"""
import json
import pathlib
import sys
import uuid

here = pathlib.Path(__file__).parent
T0 = "2026-11-03T10:00:{:06.3f}Z"


def at(seconds):
    return T0.format(seconds)


class Case:
    """One folder. Each scenario gets a feature of its own unless shared_feature: with two or more scenarios in one
    feature, the ingest's BackgroundStepsDetector reads the top-level steps they share as a Background (b0, b1, ...),
    which B's first run showed (case Bs keeps that shape on purpose)."""

    def __init__(self, folder, variants=None, shared_feature=False):
        self.folder = here / folder
        self.tests = []
        self.interactions = []
        self.expected = {}
        self.variants = variants or {"default": [], "pfs": ["--phase-from-steps", "--separate-setup"]}
        self.shared_feature = shared_feature

    def scenario(self, test, name, steps, calls, tree, end_status="passed", end_error=None, capture=(), capture_expected=None):
        feature = self.folder.name if self.shared_feature else f"{self.folder.name} {test}"
        self.tests.append(dict(event="start", testId=test, testName=name, feature=feature, timestamp=at(0)))
        for s in steps:
            event = s.pop("event", "step")
            record = dict(event=event, testId=test)
            if event == "step" and "status" not in s:
                record["status"] = "passed"
            record.update(s)
            self.tests.append(record)
        end = dict(event="end", testId=test, status=end_status, timestamp=at(59))
        if end_error:
            end["error"] = end_error
        self.tests.append(end)
        # Capture step records first, so a tie with a call keeps the file order the producer wrote.
        for c in capture:
            self.interactions.append(dict(c, testId=test, testName=name))
        expect = dict(capture_expected or {})
        for c in calls:
            path, request_at, expected = c[0], c[1], c[2]
            response_at = c[3] if len(c) > 3 and c[3] is not None else (None if request_at is None else request_at + 0.05)
            who = c[4] if len(c) > 4 else {}
            self.call(test, name, path, request_at, response_at, **who)
            expect[path] = expected
        self.expected[name] = dict(testId=test, calls=expect, tree=tree)

    def call(self, test, name, path, request_at, response_at, caller="Caller", service="svc"):
        rid = str(uuid.uuid4())
        base = dict(testId=test, testName=name, method="GET", uri=f"http://{service}/{path}", serviceName=service, callerName=caller,
                    traceId=str(uuid.uuid4()), requestResponseId=rid)
        request = dict(base, type="Request")
        if request_at is not None:
            request["timestamp"] = at(request_at)
        response = dict(base, type="Response", statusCode="200")
        if response_at is not None:
            response["timestamp"] = at(response_at)
        self.interactions.append(request)
        self.interactions.append(response)

    def write(self):
        # `python gen_cases.py L` writes only the folders whose names start with an argument, so a case added later
        # does not rewrite the inputs (fresh uuids) of cases already run.
        if sys.argv[1:] and not any(self.folder.name.startswith(a) for a in sys.argv[1:]):
            return
        self.folder.mkdir(parents=True, exist_ok=True)
        (self.folder / "tests.ndjson").write_text("\n".join(json.dumps(r) for r in self.tests) + "\n", encoding="utf-8", newline="\n")
        (self.folder / "interactions.ndjson").write_text("\n".join(json.dumps(r) for r in self.interactions) + "\n", encoding="utf-8", newline="\n")
        (self.folder / "expected.json").write_text(json.dumps(self.expected, indent=1) + "\n", encoding="utf-8", newline="\n")
        (self.folder / "variants.json").write_text(json.dumps(self.variants, indent=1) + "\n", encoding="utf-8", newline="\n")
        print(self.folder.name, len(self.tests), "test records,", len(self.interactions), "interaction records")


def step(text, seconds, ms=None, level=None, keyword=None, **more):
    s = dict(text=text)
    if keyword:
        s["keyword"] = keyword
    if seconds is not None:
        s["timestamp"] = at(seconds)
    if ms is not None:
        s["durationMs"] = ms
    if level is not None:
        s["level"] = level
    s.update(more)
    return s


def assertion(text, seconds, status="passed"):
    return dict(event="assertion", text=text, status=status, timestamp=at(seconds))


def kind_step(text, seconds, keyword=None):
    r = dict(kind="step", type="Request", uri="http://override.com/", serviceName="", callerName="", text=text,
             timestamp=at(seconds))
    if keyword:
        r["keyword"] = keyword
    return r


def raw_bar(label, seconds):
    """A step bar as an in-process store projects it: two kind: marker halves (the store-cases' shape)."""
    first = dict(type="Request", uri="http://override.com/", serviceName="", callerName="", traceId=str(uuid.uuid4()),
                 requestResponseId=str(uuid.uuid4()), timestamp=at(seconds), kind="marker", markerKind="Step",
                 plantUml=f"\nhnote across <<stepDelimiter>> #black:<color:white>{label}\n\n")
    second = dict(type="Request", uri="http://override.com/", serviceName="", callerName="", traceId=str(uuid.uuid4()),
                  requestResponseId=str(uuid.uuid4()), timestamp=at(seconds + 0.0001), kind="marker", markerKind="Step",
                  markerEnd=True)
    return [first, second]


S0_STEPS = lambda: [  # noqa: E731 - gen.py's s0, a fresh list each time
    step("the parent", 1, 5000, keyword="Given"),
    step("the first child", 2, 1000, level=1),
    step("the second child", 4, 1000, level=1),
    step("the next", 7, 1000, keyword="When"),
]
S0_CALLS = [("parent-own", 1.5, "0"), ("first-child", 2.5, "0.0"), ("second-child", 4.5, "0.1"), ("next", 7.5, "1")]
S0_TREE = ["0 Given the parent", "0.0 The first child", "0.1 The second child", "1 When the next"]

# B: depth 3, and two level-1 siblings each with a level-2 child. Bs: the same two scenarios in one feature, where
# they share their top-level steps (Given the parent, When the next) and differ only below them.
def add_b(b):
    b.scenario("b-deep3", "Depth three", [
        step("the parent", 1, 8000, keyword="Given"),
        step("the child", 2, 6000, level=1),
        step("the grandchild", 3, 4000, level=2),
        step("the great-grandchild", 4, 2000, level=3),
        step("the next", 10, 1000, keyword="When"),
    ], [("parent-own", 1.5, "0"), ("child-own", 2.5, "0.0"), ("grandchild-own", 3.5, "0.0.0"), ("great-grandchild", 4.5, "0.0.0.0"),
        ("grandchild-after", 6.5, "0.0.0"), ("child-after", 7.5, "0.0"), ("parent-after", 8.5, "0"), ("next", 10.5, "1")],
        ["0 Given the parent", "0.0 The child", "0.0.0 The grandchild", "0.0.0.0 The great-grandchild", "1 When the next"])
    b.scenario("b-sibs", "Two children, each with a child", [
        step("the parent", 1, 8000, keyword="Given"),
        step("child a", 2, 3000, level=1),
        step("child a's child", 3, 1000, level=2),
        step("child b", 5.5, 3000, level=1),
        step("child b's child", 6, 1000, level=2),
        step("the next", 10, 1000, keyword="When"),
    ], [("a-own", 2.5, "0.0"), ("a-child", 3.5, "0.0.0"), ("b-own", 5.75, "0.1"), ("b-child", 6.5, "0.1.0"), ("b-after", 7.5, "0.1"),
        ("next", 10.5, "1")],
        ["0 Given the parent", "0.0 Child a", "0.0.0 Child a's child", "0.1 Child b", "0.1.0 Child b's child", "1 When the next"])


for b in (Case("B-depth3-siblings"), Case("Bs-shared-feature", shared_feature=True)):
    add_b(b)
    b.write()

# C: overlapping windows, as concurrent steps would leave them.
c = Case("C-overlap")
c.scenario("c-l1", "Two level-1 siblings overlap", [
    step("the parent", 1, 8000, keyword="Given"),
    step("sibling one", 2, 4000, level=1),
    step("sibling two", 4, 4000, level=1),
    step("the next", 10, 1000, keyword="When"),
], [("one-only", 3, "0.0"), ("overlap", 5, "0 (common parent; 0.0 or 0.1 defensible)"), ("two-only", 7, "0.1"), ("next", 10.5, "1")],
    ["0 Given the parent", "0.0 Sibling one", "0.1 Sibling two", "1 When the next"])
c.scenario("c-l0", "Two top-level steps overlap", [
    step("the first", 1, 5000, keyword="Given"),
    step("the second", 4, 5000, keyword="When"),
], [("first-only", 2, "0"), ("overlap", 5, "null (two top-level steps share no parent)"), ("second-only", 8, "1")],
    ["0 Given the first", "1 When the second"])
c.write()

# D: a call exactly at a boundary, and the parent's own call after its children.
d = Case("D-boundary", variants={"default": [], "chrono": ["--chronological"], "pfs": ["--phase-from-steps", "--separate-setup"]})
d.scenario("d-bound", "Boundaries", [
    step("the parent", 1, 8000, keyword="Given"),
    step("child one", 2, 2000, level=1),
    step("child two", 4, 2000, level=1),
    step("the next", 9, 1000, keyword="When"),
    step("the last", 11, 1000, keyword="Then"),
], [("first-instant", 1.0, "0"), ("at-l1-boundary", 4.0, "0.1"), ("parent-after-children", 7.0, "0"), ("at-l0-boundary", 9.0, "1"),
    ("gap", 10.5, "null (no step open)"), ("last", 11.5, "2")],
    ["0 Given the parent", "0.0 Child one", "0.1 Child two", "1 When the next", "2 Then the last"])
d.scenario("d-straddle", "A call in flight across a top-level boundary", [
    step("the parent", 1, 8000, keyword="Given"),
    step("the child", 2, 2000, level=1),
    step("the next", 9, 1000, keyword="When"),
], [("straddle", 8.98, "0", 9.03), ("next-own", 9.5, "1")],
    ["0 Given the parent", "0.0 The child", "1 When the next"])
d.write()

# E: a step with no durationMs, a call with no timestamp, and steps with no timestamp.
e = Case("E-untimed")
e.scenario("e-nodur", "Steps with no durationMs", [
    step("the parent", 1, None, keyword="Given"),
    step("the child", 2, None, level=1),
    step("the next", 5, 1000, keyword="When"),
], [("parent-own", 1.5, "0"), ("child-own", 2.5, "0.0"), ("next", 5.5, "1")],
    ["0 Given the parent", "0.0 The child", "1 When the next"])
e.scenario("e-call", "Calls with no timestamp", [
    step("the parent", 1, 4000, keyword="Given"),
    step("the next", 6, 1000, keyword="When"),
], [("own", 1.5, "0"), ("untimed", None, "null (no time to place it)", None), ("half-timed", None, "0 (its response, 3.05, is in the parent)", 3.05),
    ("next", 6.5, "1")],
    ["0 Given the parent", "1 When the next"])
e.scenario("e-step-l1", "A level-1 step with no timestamp", [
    step("the parent", 1, 4000, keyword="Given"),
    step("the untimed child", None, 500, level=1),
    step("the next", 6, 1000, keyword="When"),
], [("own", 1.5, "0"), ("next", 6.5, "1")],
    ["0 Given the parent", "0.0 The untimed child", "1 When the next"])
e.scenario("e-step-l0", "A top-level step with no timestamp", [
    step("the parent", 1, 4000, keyword="Given"),
    step("an untimed step", None, 500, keyword="And"),
    step("the next", 6, 1000, keyword="When"),
], [("own", 1.5, "0"), ("next", 6.5, "2")],
    ["0 Given the parent", "1 And an untimed step", "2 When the next"])
e.write()

# F: a level that jumps, a level-1 step before any level-0 step, and a negative level.
f = Case("F-levels")
f.scenario("f-jump", "Level 0 then level 2", [
    step("the parent", 1, 8000, keyword="Given"),
    step("the jumped step", 2, 2000, level=2),
    step("the next", 10, 1000, keyword="When"),
], [("in-jump", 3, "0.0"), ("parent-after", 5, "0"), ("next", 10.5, "1")],
    ["0 Given the parent", "0.0 The jumped step", "1 When the next"])
f.scenario("f-orphan", "A level-1 step before any level-0 step", [
    step("the orphan", 1, 1000, level=1),
    step("the parent", 3, 2000, keyword="Given"),
    step("the next", 6, 1000, keyword="When"),
], [("in-orphan", 1.5, "0 (orphan kept as a row; or null with a diagnostic)"), ("parent-own", 3.5, "1"), ("next", 6.5, "2")],
    ["0 The orphan", "1 Given the parent", "2 When the next"])
f.scenario("f-negative", "A level of -1", [
    step("the parent", 1, 4000, keyword="Given"),
    step("minus one", 2, 1000, level=-1),
    step("the next", 6, 1000, keyword="When"),
], [("parent-own", 1.5, "0"), ("in-minus", 2.5, "1 (read as top level) or refused"), ("next", 6.5, "2")],
    ["0 Given the parent", "1 Minus one", "2 When the next"])
f.write()

# G: background rows and assertion rows among the levels.
g = Case("G-background-assertion")
g.scenario("g-bg", "Background steps, one nested", [
    step("a background step", 0.5, 300, keyword="Given", background=True),
    step("a background child", 0.6, 100, level=1, background=True),
    step("the parent", 1, 4000, keyword="Given"),
    step("the next", 6, 1000, keyword="When"),
], [("in-bg", 0.55, "b0"), ("in-bg-child", 0.65, "b0.0"), ("own", 1.5, "0"), ("next", 6.5, "1")],
    ["b0 Given a background step", "b0.0 A background child", "0 Given the parent", "1 When the next"])
g.scenario("g-assert", "Assertions among the levels", [
    step("the parent", 1, 8000, keyword="Given"),
    assertion("the parent holds", 2),
    step("the child", 3, 3000, level=1),
    assertion("the child holds", 4),
    step("the next", 10, 1000, keyword="When"),
    assertion("the next holds", 10.2),
], [("parent-own", 1.5, "0"), ("after-parent-assert", 2.5, "0"), ("in-child-after-assert", 4.5, "0.1"), ("next", 10.5, "1")],
    ["0 Given the parent", "0.0 [ok] The parent holds", "0.1 The child", "0.1.0 [ok] The child holds", "1 When the next", "1.0 [ok] The next holds"])
g.scenario("g-assert-first", "An assertion before any step", [
    assertion("checked before any step", 0.5),
    step("the parent", 1, 4000, keyword="Given"),
    step("the next", 6, 1000, keyword="When"),
], [("before", 0.7, "0 (the assertion's row) or null"), ("own", 1.5, "1"), ("next", 6.5, "2")],
    ["0 [ok] Checked before any step", "1 Given the parent", "2 When the next"])
g.write()

# H: s0, with the level-1 steps (or every step) also in the capture as kind: step or kind: marker records.
h = Case("H-capture-steps")
h.scenario("h-step-l1", "kind: step records for the level-1 steps", S0_STEPS(), S0_CALLS, S0_TREE,
           capture=[kind_step("the first child", 2), kind_step("the second child", 4)])
h.scenario("h-step-all", "kind: step records for every step", S0_STEPS(), S0_CALLS, S0_TREE,
           capture=[kind_step("the parent", 1, "Given"), kind_step("the first child", 2), kind_step("the second child", 4),
                    kind_step("the next", 7, "When")])
h.scenario("h-marker-l1", "kind: marker bars for the level-1 steps", S0_STEPS(), S0_CALLS, S0_TREE,
           capture=raw_bar("The first child", 2) + raw_bar("The second child", 4))
h.scenario("h-marker-all", "kind: marker bars for every step", S0_STEPS(), S0_CALLS, S0_TREE,
           capture=raw_bar("Given the parent", 1) + raw_bar("The first child", 2) + raw_bar("The second child", 4)
           + raw_bar("When the next", 7))
h.scenario("h-plain", "s0 with no capture step records (control)", S0_STEPS(), S0_CALLS, S0_TREE)
h.write()

# I: s0, and s0 with keywords on its level-1 steps, under the ordering and Setup flags.
i = Case("I-phase", variants={
    "default": [],
    "chrono": ["--chronological"],
    "setup": ["--separate-setup"],
    "pfs": ["--phase-from-steps"],
    "pfs-setup": ["--phase-from-steps", "--separate-setup"],
    "chrono-pfs-setup": ["--chronological", "--phase-from-steps", "--separate-setup"],
})
i.scenario("i-s0", "s0 as gen.py writes it", S0_STEPS(), S0_CALLS, S0_TREE)
i.scenario("i-s0k", "s0 with When and Then on its level-1 steps", [
    step("the parent", 1, 5000, keyword="Given"),
    step("the first child", 2, 1000, level=1, keyword="When"),
    step("the second child", 4, 1000, level=1, keyword="Then"),
    step("the next", 7, 1000, keyword="When"),
], S0_CALLS, ["0 Given the parent", "0.0 When the first child", "0.1 Then the second child", "1 When the next"])
i.write()

# K: step records written as each step ends (children before their parent), as a reporter's onStepEnd writes them.
# Each record still carries its step's start. In k-tie a parent and its first child start in the same millisecond.
k = Case("K-end-order")
k.scenario("k-tie", "End order, a child starting with its parent", [
    step("the first child", 1, 1000, level=1),
    step("the second child", 3, 1000, level=1),
    step("the parent", 1, 4000, keyword="Given"),
    step("the next's child", 6, 500, level=1),
    step("the next", 6, 1000, keyword="When"),
], [("in-first-child", 1.5, "0.0"), ("in-second-child", 3.5, "0.1"), ("next-own", 6.25, "1.0")],
    ["0 Given the parent", "0.0 The first child", "0.1 The second child", "1 When the next", "1.0 The next's child"])
k.scenario("k-distinct", "End order, every step starting at its own time", [
    step("the first child", 1.2, 800, level=1),
    step("the second child", 3, 1000, level=1),
    step("the parent", 1, 4000, keyword="Given"),
    step("the next's child", 6.2, 300, level=1),
    step("the next", 6, 1000, keyword="When"),
], [("in-first-child", 1.5, "0.0"), ("in-second-child", 3.5, "0.1"), ("next-own", 6.25, "1.0")],
    ["0 Given the parent", "0.0 The first child", "0.1 The second child", "1 When the next", "1.0 The next's child"])
k.write()

# J: a failing nested step, for what Failures.md names and lists under it.
j = Case("J-failing-nested")
j.scenario("j-fail", "A level-2 step fails", [
    step("the parent", 1, 8000, keyword="Given", status="failed"),
    step("the child", 2, 6000, level=1, status="failed"),
    step("the grandchild", 3, 2000, level=2, status="failed", error="boom in the grandchild"),
    step("the next", 10, 1000, keyword="When", status="skipped"),
], [("parent-own", 1.5, "0"), ("child-own", 2.5, "0.0"), ("in-grandchild", 3.5, "0.0.0"), ("child-after", 6, "0.0")],
    ["0 Given the parent", "0.0 The child", "0.0.0 The grandchild", "1 When the next"],
    end_status="failed", end_error="boom in the grandchild")
j.write()


# L: UI actions, the shape the wiki's Playwright reporter writes: kind "ui" records, User -> web, method = the action's
# label, durationMs until the next action. Backend calls the page made (web -> orders-api) sit inside an action's
# interval, so call-tree ordering nests them under it; a step starts inside an action's interval, with some of the
# action's calls before its timestamp and some after. Also: one call the page made that outlives its action (w2b), two
# calls the test made itself (caller playwright, so never under the action: p1, p2), and one onward call (orders-api ->
# db) made inside w3, which began before the step and ends after it. Expected = the step whose window holds the call's
# own request timestamp. In l-top the step that starts inside an action is level 0 (it draws a bar); in l-sub it is
# level 1 (no bar), and the Then step, level 0, starts inside the second action in both.
def ui(label, slug, seconds, ms):
    return dict(kind="ui", type="Request", method=label, uri=f"http://shop.test/{slug}", serviceName="web", callerName="User",
                callerDependencyCategory="User", timestamp=at(seconds), durationMs=ms, requestResponseId=uuid.uuid4().hex)


WEB = dict(caller="web", service="orders-api")
TEST = dict(caller="playwright", service="orders-api")
DB = dict(caller="orders-api", service="db")
UI_ACTIONS = lambda: [  # noqa: E731
    ui("page.goto", "a1-goto", 2, 10000),          # [2, 12): until the click
    ui("click Place order", "a2-click", 12, 9000),  # [12, 21): until the next click
    ui("click Orders", "a3-click", 21, 3000),       # [21, 24)
]

def l_calls(sub):
    when = "0.0" if sub else "1"
    then = "1" if sub else "2"
    return [
        ("w1", 3.0, "0", None, WEB),
        ("w2", 8.0, "0", None, WEB),
        ("w2b", 8.5, "0 (outlives its action: 8.5 to 12.5)", 12.5, WEB),
        ("p1", 9.1, "0 (the test's own call, before the step)", None, TEST),
        ("w3", 9.0, "0 (begins before the step, ends at 10.5)", 10.5, WEB),
        ("d3", 10.0, when + " (made inside w3, after the step began)", 10.2, DB),
        ("w4", 10.0 + 0.3, when, None, WEB),
        ("w5", 11.0, when + " (outlives its action: 11 to 13)", 13.0, WEB),
        ("w6", 13.0, when, None, WEB),
        ("p2", 19.0, when + " (the test's own call, before Then)", None, TEST),
        ("w7", 20.5, then + " (after Then began, in the click's interval)", None, WEB),
        ("w8", 22.0, then, None, WEB),
    ]


l = Case("L-ui-actions", variants={"default": [], "chrono": ["--chronological"]})
l.scenario("l-top", "A level-0 step starts inside a UI action", [
    step("the shop page is open", 1, 8500, keyword="Given"),           # [1, 9.5)
    step("the customer places an order", 9.5, 10500, keyword="When"),  # [9.5, 20): inside page.goto's [2, 12)
    step("the order is listed", 20, 2000, keyword="Then"),             # [20, 22): inside the click's [12, 21)
], l_calls(sub=False), ["0 Given the shop page is open", "1 When the customer places an order", "2 Then the order is listed"],
    capture=UI_ACTIONS(), capture_expected={"a1-goto": "0", "a2-click": "1", "a3-click": "2"})
l.scenario("l-sub", "A level-1 step starts inside a UI action", [
    step("the shop page is open", 1, 19000, keyword="Given"),          # [1, 20)
    step("the customer places an order", 9.5, 10500, level=1),         # [9.5, 20): inside page.goto's [2, 12)
    step("the order is listed", 20, 2000, keyword="Then"),             # [20, 22): inside the click's [12, 21)
], l_calls(sub=True), ["0 Given the shop page is open", "0.0 The customer places an order", "1 Then the order is listed"],
    capture=UI_ACTIONS(), capture_expected={"a1-goto": "0", "a2-click": "0.0", "a3-click": "1"})
l.write()
