N='report-navigation-script.js'; U='report-url-hash-function.js'; C='context-menu-script.js'; L='BackForwardLandingTests.'
M={
 'anchoring':('the browser anchors too while a landing is held', U, [("    root.style.overflowAnchor = 'none';\n    ends.forEach","    ends.forEach")], [L+'R20*',L+'R24*',L+'R19*']),
 'status':   ('the status line can be the anchor', N, [("white-space:nowrap;overflow-anchor:none'","white-space:nowrap'")], [L+'R20*',L+'R24*',L+'R19*']),
 'hold':     ('a landing is not held', U, [("function hold_landing(el, top, over) {\n    let_go_of_landing();","function hold_landing(el, top, over) {\n    let_go_of_landing(); return;")], [L+'R20*']),
 'early':    ("a scroll in the first frames is taken for the reader's", U, [("early = 10;","early = 0;")], [L+'R24*']),
 'foreign':  ("a scroll no script made lets nothing go", U, [("        let_go_of_landing();\n    }\n    var watch","    }\n    var watch")], [L+'R21*']),
 'tall':     ("the diagram's height is not saved", N, [("return out.length ? out : undefined;","return undefined;")], [L+'R19*']),
 'reserve':  ('the height is not given back', N, [("        reserve(saved.tall);\n","")], [L+'R19*']),
 'twice':    ('a box still waiting does not count as drawn', N, [("if (!box.querySelector('svg') && !box._reserved) return;","if (!box.querySelector('svg')) return;")], [L+'R19*']),
 'part':     ('a part keeps its address', N, [("        if (el.classList && el.classList.contains('puml-fragment')) return null;\n","")], [L+'R19*']),
 'zoom':     ('the zoom keeps a place of its own during a landing', C, [("        if (window._landing) return null;\n","")], [L+'R19*']),
 'layout':   ('nothing is laid out before it is aimed at', U, [("        c.style.contentVisibility = 'visible';\n","")], ['StableIdDeepLinkTests.A_sid_link_far_down_to_a_scenario_taller*',L+'R19*']),
 'inpress':  ('the scenario is given back inside the press', U, [("    return function () {\n        requestAnimationFrame(function () {\n            shown.forEach","    return function () {\n        (function (f) { f(); })(function () {\n            shown.forEach")], ['BackForwardRestoreTests.R4_*',L+'R20*']),
 'export':   ("the export keeps this page's heights", 'report-export-function.js', [("        el.style.minHeight = el.style.boxSizing = '';\n","")], ['ExportFilteredHtmlRenderingTests.A_height_the_page_holds*']),
 'back':     ('a held landing is read again', N, [("        if (back) { m.scroll = back; return; }\n","")], [L+'R29*']),
}
