N='report-navigation-script.js'; BF='BackForwardRestoreTests.'
GUARD="if (!current || current.layer || !window.innerHeight || !root.getClientRects().length) return;"
M={
 'skip':  ('a press within a second keeps the last reading', N, [("        m.scroll = capture();\n        fresh = true;\n","        var y0 = scrollTop(); if (window.__n && window.__n[0] === y0 && Date.now() - window.__n[1] < 1000) return; window.__n = [y0, Date.now()];\n        m.scroll = capture();\n        fresh = true;\n")], [BF+'R17*']),
 'travel':("the browser's Back takes no reading", N, [("leave(null, !!entry);","leave(null, false);")], [BF+'R18*']),
 'keep':  ('the page going away takes no reading of its own', N, [("leave(null, true);","leave(null);")], [BF+'R25*']),
 'unload':('nothing is written before the unload', N, [("    window.addEventListener('beforeunload', keep);\n","")], [BF+'R22*']),
 'list':  ('between two features the list is the place', N, [("if (el.localName === 'details' || !el.querySelector('details.feature')) return place;","return place;")], [BF+'R25*']),
 'rule':  ("a rule's title goes by its feature", N, [(" || el.classList.contains('rule'))) {",")) {")], [BF+'R30*']),
 'layer': ('under a layer the page is read', N, [(GUARD,"if (!current || !window.innerHeight || !root.getClientRects().length) return;")], [BF+'R27*']),
 'under': ("a layer's entry does not take the place it was opened at", N, [("            entry.scroll = current.scroll;\n","")], [BF+'R27*']),
 'hidden':('a hidden frame is read', N, [(GUARD,"if (!current || current.layer) return;")], [BF+'R31*']),
 'settle':('a page still being put back is read', N, [("        if (back) { m.scroll = back; return; }\n","")], [BF+'R29*']),
 'click': ('a click reads nothing', N, [("window.addEventListener(k, function () { if (!fresh) note(); }, { capture: true, passive: true });","")], [BF+'R28*',BF+'R26*']),
 'reread':('leave reads again whenever the page has scrolled', N, [("if (asLeft) note();","if (asLeft || !fresh) note();")], [BF+'R32*']),
 'after': ('leave always reads', N, [("if (asLeft) note();","note();")], [BF+'R23*']),
}
