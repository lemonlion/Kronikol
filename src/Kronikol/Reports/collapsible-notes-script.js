<script>
(function() {
    var SVGNS = 'http://www.w3.org/2000/svg';
    // A note's header line starts with Kronikol's header ink: `gray` before 3.30.0, a computed hex grey from
    // it (NotePalette.HeaderInk, the lightest grey that clears AA contrast on the note fills). A merged
    // report holds sources written before and after, so both forms are header lines. context-menu-script.js
    // carries the same literal (DiagramContextMenuTests checks the two match).
    var NOTE_HEADER_TAG = /^<color:(?:gray|#[0-9A-Fa-f]{6})>/;
    var NOTE_HEADER_TAG_INDENTED = new RegExp('^\\s*' + NOTE_HEADER_TAG.source.slice(1));
    // A message's key, drawn above a note's headers (PlantUmlCreator.NoteKeyLabel, #167): Kronikol's own markup, never
    // a payload's, whose '<' is escaped. It is not payload, so the JSON and YAML views and the copies leave it out with
    // the headers, and it is not a header, so hiding headers leaves it in view. context-menu-script.js carries the same
    // literal.
    var NOTE_KEY_LINE = /^<b>Key<\/b> /;
    var NOTE_KEY_LINE_INDENTED = /^(\s*)<b>Key<\/b> /;
    function isNoteMetaLine(trimmed) { return NOTE_HEADER_TAG.test(trimmed) || NOTE_KEY_LINE.test(trimmed); }

    // ── Copy fidelity: undoing the breaks Kronikol wrote ────────────────────
    // A break in a note body is a DISPLAY decision — the width budget's, not the payload's — so every
    // path that hands note text back to a reader has to take them out again, or a token cut mid-way
    // is copied in two pieces and does not parse. The generator marks the breaks it inserts; these
    // two functions are the browser half of DiagramWidth.RejoinMarkedLines and must agree with it:
    // longest marker first, a marker with `~` in front is the PAYLOAD's own text and never a break,
    // and CRLF is normalised so splitting on \n does not leave a \r between the text and its marker.
    //
    // Run this BEFORE reversing the creole escaping, never after: unescaping turns a payload's escaped
    // `<U+200B>` text (`<U+003C><U+200B>U+200B>`, or `~<U+200B>` before DIAGRAM_COLOURS_PLAN §12.5) into a
    // bare marker and the distinction the whole mechanism rests on is gone.
    var NOTE_JOIN_MARKER = '<U+' + '200B>';
    var NOTE_JOIN_SPACE_MARKER = NOTE_JOIN_MARKER + NOTE_JOIN_MARKER;

    // A creole escape (`~` and what it protects) or a code point (<U+hhhh>, 3.30.1: the generator writes
    // captured text PlantUML would act on that way), read in one pass: `~<U+0027>` is an escaped `<` and then
    // the payload's own text. A zero-width space paints nothing and is dropped. context-menu-script.js
    // carries the same literal (DiagramContextMenuTests checks the two match).
    var NOTE_ESCAPE = /~([\/*_\-"\[<#=])|<U\+([0-9A-Fa-f]{4,6})>/g;

    function decodeNoteEscapes(text) {
        return text.replace(NOTE_ESCAPE, function(m, escaped, hex) {
            if (escaped !== undefined) return escaped;
            var cp = parseInt(hex, 16);
            if (cp === 0x200b) return '';
            if ((cp >= 0xd800 && cp <= 0xdfff) || cp > 0x10ffff) return m;
            return String.fromCodePoint(cp);
        });
    }

    function endsWithOwnMarker(line, marker) {
        if (line.length < marker.length || line.slice(-marker.length) !== marker) return false;
        return !(line.length > marker.length && line.charAt(line.length - marker.length - 1) === '~');
    }

    function rejoinWrappedNoteLines(text) {
        if (!text || text.indexOf(NOTE_JOIN_MARKER) < 0) return text;
        var lines = text.replace(/\r\n/g, '\n').replace(/\r/g, '\n').split('\n');
        var out = '';
        for (var i = 0; i < lines.length; i++) {
            var line = lines[i];
            var last = i === lines.length - 1;
            if (!last && endsWithOwnMarker(line, NOTE_JOIN_SPACE_MARKER)) {
                out += line.slice(0, line.length - NOTE_JOIN_SPACE_MARKER.length) + ' ';
            } else if (!last && endsWithOwnMarker(line, NOTE_JOIN_MARKER)) {
                out += line.slice(0, line.length - NOTE_JOIN_MARKER.length);
            } else {
                out += line + (last ? '' : '\n');
            }
        }
        return out;
    }

    // FocusFields wraps each line of a payload in its emphasis after the generator has broken a long run into pieces,
    // each ending in the join marker. Where the generator's line ends are LF it wraps each piece, so a piece's marker
    // sits inside its closing tags and the next piece opens the same tags again; where they are CRLF one pair spans the
    // pieces. Taking the inner tags off gives the CRLF form, whose pieces join as a payload's without emphasis do, and
    // whose one pair then comes off the joined line (5.4.0).
    var EMPHASIS_CLOSED_AFTER_MARKER = /^([\s\S]*?)((?:<\/(?:b|i|u|color|size)>)+)(\r?)$/;
    var EMPHASIS_OPENED = /^(?:<(?:b|i|u|color:[^>]+|size:\d+)>)+/;
    function emphasisNames(tags) {
        return (tags.match(/<\/?(?:b|i|u|color|size)\b/g) || []).map(function(t) { return t.replace(/[<\/]/g, ''); });
    }
    function liftEmphasisOverJoins(lines) {
        var out = lines.slice();
        for (var i = 0; i < out.length - 1; i++) {
            var closed = EMPHASIS_CLOSED_AFTER_MARKER.exec(out[i]);
            if (!closed || !endsWithOwnMarker(closed[1], NOTE_JOIN_MARKER)) continue;
            var opened = EMPHASIS_OPENED.exec(out[i + 1]);
            if (!opened || emphasisNames(opened[0]).join() !== emphasisNames(closed[2]).reverse().join()) continue;
            out[i] = closed[1] + closed[3];
            out[i + 1] = out[i + 1].slice(opened[0].length);
        }
        return out;
    }

    // The engine resolves the marker to a real zero-width space, so it reaches the PAINTED svg text.
    // Anything reading note text out of the DOM rather than out of the source has to drop it.
    function stripZeroWidth(text) {
        return text ? text.replace(/\u200b/g, '') : text;
    }

    // One rule with the deep search, whose results name a note by the index this gives it (report-search-index.js)
    function parseNoteBlocks(source) {
        return kronParseNoteBlocks(source);
    }

    // Whether text that starts with { is one JSON object, or the start of one cut short: its first brace opens an object
    // (a key or } comes next) and closes at the text's end or not at all, braces in strings left alone.
    function oneJsonObject(raw) {
        if (!/^\{\s*["}]/.test(raw)) return false;
        var depth = 0, inString = false;
        for (var i = 0; i < raw.length; i++) {
            var c = raw.charAt(i);
            if (inString) { if (c === '\\') i++; else if (c === '"') inString = false; continue; }
            if (c === '"') inString = true;
            else if (c === '{' || c === '[') depth++;
            else if ((c === '}' || c === ']') && --depth === 0) return i === raw.length - 1;
        }
        return true;
    }

    function getNotePreview(contentLines) {
        var nonGray = contentLines.map(function(l) { return l.trim(); })
            .filter(function(l) { return !isNoteMetaLine(l); });
        var raw = nonGray.join(' ').trim();
        if (!raw) return '';
        // A JSON body's braces say nothing on one line (5.0.0): the opening one goes, and the closing one too when the
        // whole body fits. "{}" stays as it is, and so do braces that are not one object's: until 5.2.7 two objects (one
        // a line, as NDJSON writes them) previewed as "a":1} {"b":2, and a template's {{name}} as {name}.
        if (raw.charAt(0) === '{' && oneJsonObject(raw)) {
            var body = raw.replace(/^\{\s*/, '');
            var whole = body.replace(/\s*\}$/, '');
            if (whole && whole !== body && whole.length <= 60) return whole;
            if (whole) raw = body;
        }
        if (raw.length <= 60) return raw;
        // The preview is drawn, so the cut never splits a <…> (a code point or a tag) nor strands a `~`.
        var cut = 60;
        var open = raw.lastIndexOf('<', cut - 1);
        if (open >= 0 && raw.indexOf('>', open) >= cut) cut = open;
        while (cut > 0 && raw.charAt(cut - 1) === '~') cut--;
        return raw.substring(0, cut) + '...';
    }

    function hasNoteFill(pathEl) {
        var fill = (pathEl.getAttribute('fill') || '').toLowerCase().trim();
        if (!fill || fill === 'none' || fill === 'transparent') return false;
        if (fill === '#000000' || fill === '#000' || fill === 'black' || fill === 'rgb(0,0,0)') return false;
        if (/^#[0-9a-f]{6}00$/.test(fill)) return false;
        return true;
    }

    // Detect the small triangular fold path that is characteristic of
    // PlantUML note shapes. This distinguishes notes from participant
    // shapes (entity boxes, database cylinders, queue shapes), which
    // also produce path+text groups but never have a fold triangle.
    // Works regardless of theme or note fill color.
    function hasNoteFoldTriangle(paths) {
        if (paths.length < 2) return false;
        try {
            // Find the largest path as the body reference (not always paths[0]
            // when PlantUML adds extra decorative paths for large/anchored notes)
            var bodyBB = null;
            var bodyIdx = -1;
            for (var bi = 0; bi < paths.length; bi++) {
                var bb = paths[bi].getBBox();
                if (bb.width <= 0 || bb.height <= 0) continue;
                if (!bodyBB || (bb.width * bb.height) > (bodyBB.width * bodyBB.height)) {
                    bodyBB = bb;
                    bodyIdx = bi;
                }
            }
            if (!bodyBB) return false;
            for (var pi = 0; pi < paths.length; pi++) {
                if (pi === bodyIdx) continue;
                var fBB = paths[pi].getBBox();
                if (fBB.width <= 0 || fBB.height <= 0) continue;
                var smallEnough = (fBB.width < bodyBB.width * 0.5 && fBB.height < bodyBB.height * 0.5)
                    || (fBB.width < 25 && fBB.height < 25);
                if (!smallEnough) continue;
                if (fBB.width > bodyBB.width * 0.9 && fBB.height > bodyBB.height * 0.9) continue;
                var tol = 3;
                var atRight = Math.abs((fBB.x + fBB.width) - (bodyBB.x + bodyBB.width)) < tol;
                var atLeft = Math.abs(fBB.x - bodyBB.x) < tol;
                var atTop = Math.abs(fBB.y - bodyBB.y) < tol;
                var atBot = Math.abs((fBB.y + fBB.height) - (bodyBB.y + bodyBB.height)) < tol;
                if ((atRight || atLeft) && (atTop || atBot)) return true;
            }
        } catch(e) {}
        return false;
    }

    function findNoteGroups(svg) {
        var mainG = null;
        for (var i = 0; i < svg.children.length; i++) {
            if (svg.children[i].tagName === 'g') { mainG = svg.children[i]; break; }
        }
        if (!mainG) return [];
        var children = Array.from(mainG.children);
        var candidates = [];
        var ci = 0;
        while (ci < children.length) {
            if (children[ci].tagName === 'g') { ci++; continue; }
            if (children[ci].tagName === 'path' && hasNoteFill(children[ci])) {
                var grp = { paths: [], texts: [] };
                var startFill = (children[ci].getAttribute('fill') || '').toLowerCase();
                while (ci < children.length && children[ci].tagName === 'path') {
                    var pFill = (children[ci].getAttribute('fill') || '').toLowerCase();
                    var sameFill = pFill === startFill;
                    var transparent = !pFill || pFill === 'none' || pFill === 'transparent'
                        || pFill === '#00000000' || /^#[0-9a-f]{6}00$/.test(pFill);
                    if (!sameFill && !transparent && hasNoteFill(children[ci])) break;
                    grp.paths.push(children[ci]);
                    ci++;
                }
                // Compute note bounding box as the union of ALL collected paths
                var noteBox = null;
                for (var nbi = 0; nbi < grp.paths.length; nbi++) {
                    try {
                        var bb = grp.paths[nbi].getBBox();
                        if (bb.width <= 0 && bb.height <= 0) continue;
                        if (!noteBox) {
                            noteBox = { x: bb.x, y: bb.y, right: bb.x + bb.width, bottom: bb.y + bb.height };
                        } else {
                            if (bb.x < noteBox.x) noteBox.x = bb.x;
                            if (bb.y < noteBox.y) noteBox.y = bb.y;
                            if (bb.x + bb.width > noteBox.right) noteBox.right = bb.x + bb.width;
                            if (bb.y + bb.height > noteBox.bottom) noteBox.bottom = bb.y + bb.height;
                        }
                    } catch(e) {}
                }
                // Collect text elements. PlantUML Creole markup (e.g. ..text..
                // separators) inserts <line>, <path>, <rect>, <circle> elements
                // inside notes between paths and texts. Skip any non-text
                // element that is visually inside the note bounding box.
                while (ci < children.length) {
                    var tag = children[ci].tagName;
                    if (tag === 'text') { grp.texts.push(children[ci]); ci++; }
                    else if (noteBox && tag !== 'g') {
                        try {
                            var ebb = children[ci].getBBox();
                            if (ebb.x >= noteBox.x - 2 && ebb.x + ebb.width <= noteBox.right + 2
                                && ebb.y >= noteBox.y - 2 && ebb.y + ebb.height <= noteBox.bottom + 2) {
                                ci++;
                            } else { break; }
                        } catch(e) { break; }
                    }
                    else { break; }
                }
                if (grp.paths.length > 0 && grp.texts.length > 0) {
                    candidates.push(grp);
                }
            } else {
                ci++;
            }
        }
        // Sweep for orphaned text elements that fall within a candidate's
        // bounding box but weren't collected in the forward scan. This
        // handles PlantUML Creole separators (..text..) which render text
        // and line elements BEFORE the note's path elements in DOM order.
        // Each text's box is read once for every candidate: the engine draws a word to a <text>, so reading every text
        // again for each note read thousands of boxes per note on a diagram with long payloads.
        var textBoxes = new Map();
        function textBox(t) {
            var b = textBoxes.get(t);
            if (b === undefined) {
                try { b = t.getBBox(); } catch (e) { b = null; }
                textBoxes.set(t, b);
            }
            return b;
        }
        candidates.forEach(function(grp) {
            var nb = null;
            for (var nbi = 0; nbi < grp.paths.length; nbi++) {
                try {
                    var pbb = grp.paths[nbi].getBBox();
                    if (pbb.width <= 0 && pbb.height <= 0) continue;
                    if (!nb) { nb = { x: pbb.x, y: pbb.y, r: pbb.x + pbb.width, b: pbb.y + pbb.height }; }
                    else {
                        if (pbb.x < nb.x) nb.x = pbb.x;
                        if (pbb.y < nb.y) nb.y = pbb.y;
                        if (pbb.x + pbb.width > nb.r) nb.r = pbb.x + pbb.width;
                        if (pbb.y + pbb.height > nb.b) nb.b = pbb.y + pbb.height;
                    }
                } catch(e) {}
            }
            if (!nb) return;
            var collected = new Set(grp.texts);
            for (var oi = 0; oi < children.length; oi++) {
                if (children[oi].tagName !== 'text') continue;
                if (collected.has(children[oi])) continue;
                var tb = textBox(children[oi]);
                if (tb && tb.x >= nb.x - 2 && tb.x + tb.width <= nb.r + 2
                    && tb.y >= nb.y - 2 && tb.y + tb.height <= nb.b + 2) {
                    grp.texts.push(children[oi]);
                }
            }
        });

        // Filter to groups with the note fold triangle — this excludes
        // participant shapes (entity/database/queue boxes) that also
        // produce path+text groups but lack the fold. Falls back to all
        // candidates if fold detection finds nothing (unusual rendering).
        var foldGroups = candidates.filter(function(g) { return hasNoteFoldTriangle(g.paths); });
        return foldGroups.length > 0 ? foldGroups : candidates;
    }

    function getNoteBBox(grp) {
        var minX = Infinity, minY = Infinity, maxX = -Infinity, maxY = -Infinity;
        grp.paths.concat(grp.texts).forEach(function(el) {
            try {
                var bb = el.getBBox();
                if (bb.x < minX) minX = bb.x;
                if (bb.y < minY) minY = bb.y;
                if (bb.x + bb.width > maxX) maxX = bb.x + bb.width;
                if (bb.y + bb.height > maxY) maxY = bb.y + bb.height;
            } catch(e) {}
        });
        return { x: minX, y: minY, width: maxX - minX, height: maxY - minY };
    }

    // How many rows a note's text is actually DRAWN on. PlantUML emits one <text> element per
    // word, so the rows are the distinct y values — the same grouping the E2E facts use to read a
    // rendered note back.
    function paintedRowCount(grp) {
        if (!grp || !grp.texts) return 0;
        var rows = {};
        var count = 0;
        for (var i = 0; i < grp.texts.length; i++) {
            var y = grp.texts[i].getAttribute('y');
            if (y === null || rows[y]) continue;
            rows[y] = true;
            count++;
        }
        return count;
    }

    function isLongNote(contentLines, truncateLines, headersHidden) {
        var limit = truncateLines || window._truncateLines;
        if (!contentLines) return false;
        if (!headersHidden) return contentLines.length > limit;
        var count = 0;
        var afterGray = false;
        for (var i = 0; i < contentLines.length; i++) {
            var trimmed = contentLines[i].trim();
            if (NOTE_HEADER_TAG.test(trimmed)) { afterGray = true; continue; }
            if (afterGray && trimmed === '') continue;
            afterGray = false;
            count++;
        }
        return count > limit;
    }

    // noteStep: 0=collapsed, 1=truncated, 2=expanded (3=truncated on way back down)
    function noteStepState(step) {
        if (step === 0) return 'collapsed';
        if (step === 2) return 'expanded';
        return 'truncated';
    }

    // A collapsed payload already shows all of itself when it has one line to show (its headers hidden, or none)
    // and its one-line preview is that line in full ("1 row"): its + and bottom ▼ would open nothing (5.0.0).
    function collapsedIsWhole(contentLines, hdrHidden) {
        if (!contentLines) return false;
        var shown = [];
        for (var i = 0; i < contentLines.length; i++) {
            var t = contentLines[i].trim();
            if (NOTE_HEADER_TAG.test(t)) { if (!hdrHidden) return false; continue; }
            if (t !== '') shown.push(t);
        }
        if (shown.length > 1) return false;
        return !shown.length || getNotePreview(contentLines) === shown[0];
    }

    // For the mouse only: no tabindex, role or key handling, shown on hover. A diagram far from the screen gets its buttons
    // only as it comes near; "Accessibility" above processRenderQueue says what a keyboard route needs (5.1.1).
    function createNoteButtons(svg, bbox, noteStep, onExpand, onContract, onTruncate, onCycle, contentLines, grp, container, forceIsLong, formatInfo, appearanceInfo, boxed) {
        var size = 12;
        var topSize = 14;
        var pad = 3;
        var state = noteStepState(noteStep);
        var hdrHidden = container._headersHidden !== undefined ? container._headersHidden : (container.parentElement && container.parentElement._headersHidden) || window._headersHidden;
        var longNote = forceIsLong || isLongNote(contentLines, container._truncateLines, hdrHidden);
        // a collapsed note that already shows all of itself gets no + and no bottom ▼, which would open nothing
        var shownWhole = state === 'collapsed' && collapsedIsWhole(contentLines, hdrHidden);
        var buttons = [];
        // Keep the reader's place (5.0.0, plans/OPTION_C_PLAN.md R17.9): a note made shorter from its lower part (its
        // bottom buttons, or a click low in a tall note) pulled everything below it up past the window, so the reader
        // landed somewhere else, often in another scenario. Once the diagram is drawn again, the note's new bottom is
        // brought to where the click was. A diagram drawn in fragments is watched through the diagram that owns them,
        // as drawing it again replaces every fragment and the owner carries the rendering flag.
        var host = container.classList && container.classList.contains('puml-fragment') && container.parentElement
            ? container.parentElement : container;
        // The note clicked is this one: its own hover rect, and once drawn again the hover rect of the note with its index
        // in the source, which every note given buttons has. Until 5.2.7 it was the first note whose place in its picture
        // held this one's corner, among the notes of every fragment, so a click in a later fragment found an earlier
        // fragment's note in that place and kept nobody's place.
        function keepPlace(fn, ev) {
            var y = ev && typeof ev.clientY === 'number' ? ev.clientY : null;
            var original = hoverRect._noteOriginal;
            var before = hoverRect.getBoundingClientRect();
            var oldSvg = host.querySelector('svg');
            fn();
            if (y === null || y < before.top + before.height / 2) return;
            var t0 = Date.now();
            (function wait() {
                var now = host.querySelector('svg');
                var ready = now && now !== oldSvg && !host._noteRendering && host.querySelector('svg .note-hover-rect');
                if (!ready) { if (Date.now() - t0 < 10000) setTimeout(wait, 50); return; }
                var all = host.querySelectorAll('svg .note-hover-rect'), r = null;
                for (var i = 0; i < all.length && !r; i++) if (all[i]._noteOriginal === original) r = all[i];
                if (!r) return;
                var rb = r.getBoundingClientRect();
                if (rb.height >= before.height - 1) return;
                var want = Math.min(y + 8, window.innerHeight - 24);
                if (Math.abs(rb.bottom - want) > 1) window.scrollBy({ top: rb.bottom - want, behavior: 'instant' });
            })();
        }
        var formatBtn = null;
        var widthBtn = null;
        // The top-right buttons sit side by side from the note's right edge, with no gap where a hidden button (an
        // ineligible format or width button) would be (5.0.0, R17.14); each is made at the first place and moved by a
        // transform, which also carries a tall note's scroll offset. The triangles are drawn, not set as text, 2 px
        // clear of their button's top and bottom edges in every browser (R17.13).
        var topRight = [];
        var upTop = null;
        function drawnTriangle(x, y, w, h, up, inset) {
            // inset: clearance from the button's top and bottom edges (2 px; the top-right toggle's 3 px, item 24)
            var i = inset || 2;
            var th = h - 2 * i, tw = th * 1.25, cx = x + w / 2, top = y + i, bot = y + h - i;
            var pts = up ? [cx - tw / 2, bot, cx + tw / 2, bot, cx, top] : [cx - tw / 2, top, cx + tw / 2, top, cx, bot];
            var p = document.createElementNS(SVGNS, 'polygon');
            p.setAttribute('points', pts.map(function(v) { return +v.toFixed(2); }).join(' '));
            p.setAttribute('fill', '#666');
            p.style.pointerEvents = 'none';
            return p;
        }
        // Every button says what a click does (5.0.0, plans/OPTION_C_PLAN.md S9, D42): a drawn triangle has no glyph
        // to go by, so each button is given its title by name when it is made. Returns the button's rect.
        function giveTitle(rect, text) {
            var t = document.createElementNS(SVGNS, 'title');
            t.textContent = text;
            rect.appendChild(t);
            return rect;
        }
        function packTopRight(dy) {
            var k = 0;
            topRight.forEach(function(b) {
                if (dy !== undefined) b._followDy = dy;
                if (b.style.display === 'none') return;
                b.setAttribute('transform', 'translate(' + (-k * (topSize + pad)) + ',' + (b._followDy || 0) + ')');
                k++;
            });
        }

        // One top-right glyph button, made at the first place from the note's right edge (packTopRight moves it).
        // Created hidden when `lazy`: eligibility is decided on the note's first hover, never in a per-render sweep.
        function glyphButton(glyph, title, onClick, btnName, lazy) {
            var gx = bbox.x + bbox.width - topSize - pad;
            var gy = bbox.y + pad;
            var g = document.createElementNS(SVGNS, 'g');
            g.setAttribute('class', 'note-toggle-icon note-' + btnName + '-btn');
            g.setAttribute('data-note-btn', btnName);
            g.style.cursor = 'pointer';
            g.style.opacity = '0';
            if (lazy) g.style.display = 'none';
            var bg = document.createElementNS(SVGNS, 'rect');
            bg.setAttribute('x', gx); bg.setAttribute('y', gy);
            bg.setAttribute('width', topSize); bg.setAttribute('height', topSize);
            bg.setAttribute('rx', '2'); bg.setAttribute('fill', '#ffffff');
            bg.setAttribute('stroke', '#999'); bg.setAttribute('stroke-width', '0.5');
            var titleEl = document.createElementNS(SVGNS, 'title');
            titleEl.textContent = title;
            bg.appendChild(titleEl);
            g.appendChild(bg);
            var sym = document.createElementNS(SVGNS, 'text');
            sym.setAttribute('x', gx + topSize / 2); sym.setAttribute('y', gy + topSize - 3);
            sym.setAttribute('text-anchor', 'middle'); sym.setAttribute('font-size', '10');
            sym.setAttribute('font-family', 'sans-serif'); sym.setAttribute('fill', '#666');
            sym.setAttribute('font-weight', 'bold');
            sym.style.pointerEvents = 'none';
            sym.textContent = glyph;
            g.appendChild(sym);
            bg.addEventListener('click', function(ev) { ev.stopPropagation(); onClick(); });
            bg.addEventListener('dblclick', function(ev) { ev.stopPropagation(); ev.preventDefault(); });
            return g;
        }

        // Top-right area: contract buttons — shown when expanded or truncated
        if (state === 'expanded' || state === 'truncated') {
            // For expanded long notes: ▴ arrow to the left of −
            if (state === 'expanded' && longNote) {
                var ax = bbox.x + bbox.width - topSize - pad;
                var ay = bbox.y + pad;
                var ga = document.createElementNS(SVGNS, 'g');
                ga.setAttribute('class', 'note-toggle-icon');
                ga.style.cursor = 'pointer';
                ga.style.opacity = '0';
                var bgA = document.createElementNS(SVGNS, 'rect');
                bgA.setAttribute('x', ax); bgA.setAttribute('y', ay);
                bgA.setAttribute('width', topSize); bgA.setAttribute('height', topSize);
                bgA.setAttribute('rx', '2'); bgA.setAttribute('fill', '#ffffff');
                bgA.setAttribute('stroke', '#999'); bgA.setAttribute('stroke-width', '0.5');
                ga.appendChild(giveTitle(bgA, 'Cut this box back to the line limit'));
                ga.setAttribute('data-note-btn', 'truncate');
                ga.appendChild(drawnTriangle(ax, ay, topSize, topSize, true, 3));
                bgA.addEventListener('click', function(ev) { ev.stopPropagation(); keepPlace(onTruncate, ev); });
                bgA.addEventListener('dblclick', function(ev) { ev.stopPropagation(); ev.preventDefault(); });
                buttons.push(ga);
                upTop = ga;
            }
            // − (minus) button — top-right
            var ix = bbox.x + bbox.width - topSize - pad;
            var iy = bbox.y + pad;
            var gc = document.createElementNS(SVGNS, 'g');
            gc.setAttribute('class', 'note-toggle-icon');
            gc.setAttribute('data-note-btn', 'minus');
            gc.style.cursor = 'pointer';
            gc.style.opacity = '0';
            var bgC = document.createElementNS(SVGNS, 'rect');
            bgC.setAttribute('x', ix); bgC.setAttribute('y', iy);
            bgC.setAttribute('width', topSize); bgC.setAttribute('height', topSize);
            bgC.setAttribute('rx', '2'); bgC.setAttribute('fill', '#ffffff');
            bgC.setAttribute('stroke', '#999'); bgC.setAttribute('stroke-width', '0.5');
            gc.appendChild(giveTitle(bgC, 'Fold this box to one line'));
            var symC = document.createElementNS(SVGNS, 'line');
            symC.setAttribute('x1', ix + 3); symC.setAttribute('y1', iy + topSize / 2);
            symC.setAttribute('x2', ix + topSize - 3); symC.setAttribute('y2', iy + topSize / 2);
            symC.setAttribute('stroke', '#666'); symC.setAttribute('stroke-width', '2');
            symC.setAttribute('stroke-linecap', 'round');
            symC.style.pointerEvents = 'none';
            gc.appendChild(symC);
            bgC.addEventListener('click', function(ev) { ev.stopPropagation(); keepPlace(onContract, ev); });
            bgC.addEventListener('dblclick', function(ev) { ev.stopPropagation(); ev.preventDefault(); });
            buttons.push(gc);
            topRight.push(gc);
            if (upTop) topRight.push(upTop);

            // JSON ⇄ YAML format toggle — joins the top-right cluster to the
            // left of − (and ▲). Created hidden: eligibility is computed
            // lazily on the note's first hover (_noteShowButtons), so it only
            // ever shows for notes whose text reconstructs into valid JSON.
            if (formatInfo) {
                var fx = bbox.x + bbox.width - topSize - pad;
                var fy = bbox.y + pad;
                var gf = document.createElementNS(SVGNS, 'g');
                gf.setAttribute('class', 'note-toggle-icon note-format-btn');
                gf.setAttribute('data-note-btn', 'format');
                gf.style.cursor = 'pointer';
                gf.style.opacity = '0';
                gf.style.display = 'none';
                var bgF = document.createElementNS(SVGNS, 'rect');
                bgF.setAttribute('x', fx); bgF.setAttribute('y', fy);
                bgF.setAttribute('width', topSize); bgF.setAttribute('height', topSize);
                bgF.setAttribute('rx', '2'); bgF.setAttribute('fill', '#ffffff');
                bgF.setAttribute('stroke', '#999'); bgF.setAttribute('stroke-width', '0.5');
                var titleF = document.createElementNS(SVGNS, 'title');
                titleF.textContent = formatInfo.format === 'yaml' ? 'Show payload as JSON' : 'Show payload as YAML';
                bgF.appendChild(titleF);
                gf.appendChild(bgF);
                var symF = document.createElementNS(SVGNS, 'text');
                symF.setAttribute('x', fx + topSize / 2); symF.setAttribute('y', fy + topSize - 3);
                symF.setAttribute('text-anchor', 'middle'); symF.setAttribute('font-size', '10');
                symF.setAttribute('font-family', 'sans-serif'); symF.setAttribute('fill', '#666');
                symF.setAttribute('font-weight', 'bold');
                symF.style.pointerEvents = 'none';
                // The glyph names the format a click switches TO
                symF.textContent = formatInfo.format === 'yaml' ? 'J' : 'Y';
                gf.appendChild(symF);
                bgF.addEventListener('click', function(ev) { ev.stopPropagation(); formatInfo.onToggle(); });
                bgF.addEventListener('dblclick', function(ev) { ev.stopPropagation(); ev.preventDefault(); });
                formatBtn = gf;
                buttons.push(gf);
                topRight.push(gf);
            }

            // The full-width toggle. (4.0.0 removed the opt-in monospace glyph that could sit before it.)
            if (appearanceInfo) {
                widthBtn = glyphButton(
                    appearanceInfo.width === 'full' ? '\u2192\u2190' : '\u2194',
                    appearanceInfo.width === 'full' ? 'Back to the default width' : 'Widen this box to fill the diagram',
                    function() { appearanceInfo.onToggleWidth(); }, 'width', appearanceInfo.width !== 'full');
                buttons.push(widthBtn);
                topRight.push(widthBtn);
            }
        }

        // + (plus) button — top-right, shown when collapsed
        if (state === 'collapsed' && !shownWhole) {
            var px = bbox.x + bbox.width - topSize - pad;
            var py = bbox.y + pad;
            var gp = document.createElementNS(SVGNS, 'g');
            gp.setAttribute('class', 'note-toggle-icon');
            gp.setAttribute('data-note-btn', 'plus');
            gp.style.cursor = 'pointer';
            gp.style.opacity = '0';
            var bgP = document.createElementNS(SVGNS, 'rect');
            bgP.setAttribute('x', px); bgP.setAttribute('y', py);
            bgP.setAttribute('width', topSize); bgP.setAttribute('height', topSize);
            bgP.setAttribute('rx', '2'); bgP.setAttribute('fill', '#ffffff');
            bgP.setAttribute('stroke', '#999'); bgP.setAttribute('stroke-width', '0.5');
            gp.appendChild(giveTitle(bgP, longNote ? 'Open this box to the line limit' : 'Open this box in full'));
            var symPH = document.createElementNS(SVGNS, 'line');
            symPH.setAttribute('x1', px + 3); symPH.setAttribute('y1', py + topSize / 2);
            symPH.setAttribute('x2', px + topSize - 3); symPH.setAttribute('y2', py + topSize / 2);
            symPH.setAttribute('stroke', '#666'); symPH.setAttribute('stroke-width', '2');
            symPH.setAttribute('stroke-linecap', 'round');
            symPH.style.pointerEvents = 'none';
            gp.appendChild(symPH);
            var symPV = document.createElementNS(SVGNS, 'line');
            symPV.setAttribute('x1', px + topSize / 2); symPV.setAttribute('y1', py + 3);
            symPV.setAttribute('x2', px + topSize / 2); symPV.setAttribute('y2', py + topSize - 3);
            symPV.setAttribute('stroke', '#666'); symPV.setAttribute('stroke-width', '2');
            symPV.setAttribute('stroke-linecap', 'round');
            symPV.style.pointerEvents = 'none';
            gp.appendChild(symPV);
            bgP.addEventListener('click', function(ev) { ev.stopPropagation(); onExpand(); });
            bgP.addEventListener('dblclick', function(ev) { ev.stopPropagation(); ev.preventDefault(); });
            buttons.push(gp);
            topRight.push(gp);
        }

        // Bottom-center expand button (▾) — shown when collapsed or truncated
        if ((state === 'collapsed' && !shownWhole) || state === 'truncated') {
            // A truncated note can go either way, so its bottom holds ▲ (collapse) and ▼ (expand) side by side,
            // each two thirds of the single button's width (5.0.0, R17.15).
            var pair = state === 'truncated';
            var expandW = pair ? size * 2 : size * 3;
            var expandH = size;
            var ex = bbox.x + (bbox.width - (pair ? expandW * 2 + pad : expandW)) / 2 + (pair ? expandW + pad : 0);
            var ey = bbox.y + bbox.height - expandH - pad;
            var ge = document.createElementNS(SVGNS, 'g');
            ge.setAttribute('class', 'note-toggle-icon');
            ge.style.cursor = 'pointer';
            ge.style.opacity = '0';
            var bgE = document.createElementNS(SVGNS, 'rect');
            bgE.setAttribute('x', ex); bgE.setAttribute('y', ey);
            bgE.setAttribute('width', expandW); bgE.setAttribute('height', expandH);
            bgE.setAttribute('rx', '2'); bgE.setAttribute('fill', '#ffffff');
            bgE.setAttribute('stroke', '#999'); bgE.setAttribute('stroke-width', '0.5');
            ge.appendChild(giveTitle(bgE, 'Show more of this box'));
            ge.setAttribute('data-note-btn', 'expand-bottom');
            ge.appendChild(drawnTriangle(ex, ey, expandW, expandH, false));
            bgE.addEventListener('click', function(ev) { ev.stopPropagation(); onExpand(); });
            bgE.addEventListener('dblclick', function(ev) { ev.stopPropagation(); ev.preventDefault(); });
            buttons.push(ge);
            if (pair) {
                var cxp = ex - expandW - pad;
                var gcp = document.createElementNS(SVGNS, 'g');
                gcp.setAttribute('class', 'note-toggle-icon');
                gcp.setAttribute('data-note-btn', 'collapse-bottom');
                gcp.style.cursor = 'pointer';
                gcp.style.opacity = '0';
                var bgCP = document.createElementNS(SVGNS, 'rect');
                bgCP.setAttribute('x', cxp); bgCP.setAttribute('y', ey);
                bgCP.setAttribute('width', expandW); bgCP.setAttribute('height', expandH);
                bgCP.setAttribute('rx', '2'); bgCP.setAttribute('fill', '#ffffff');
                bgCP.setAttribute('stroke', '#999'); bgCP.setAttribute('stroke-width', '0.5');
                gcp.appendChild(giveTitle(bgCP, 'Fold this box to one line'));
                gcp.appendChild(drawnTriangle(cxp, ey, expandW, expandH, true));
                bgCP.addEventListener('click', function(ev) { ev.stopPropagation(); keepPlace(onContract, ev); });
                bgCP.addEventListener('dblclick', function(ev) { ev.stopPropagation(); ev.preventDefault(); });
                buttons.push(gcp);
            }
        }

        // Bottom-center contract button (▴) — shown when expanded and long note
        if (state === 'expanded' && longNote) {
            var contractW = size * 3;
            var contractH = size;
            var cx = bbox.x + (bbox.width - contractW) / 2;
            var cy = bbox.y + bbox.height - contractH - pad;
            var gbc = document.createElementNS(SVGNS, 'g');
            gbc.setAttribute('class', 'note-toggle-icon');
            gbc.style.cursor = 'pointer';
            gbc.style.opacity = '0';
            var bgBC = document.createElementNS(SVGNS, 'rect');
            bgBC.setAttribute('x', cx); bgBC.setAttribute('y', cy);
            bgBC.setAttribute('width', contractW); bgBC.setAttribute('height', contractH);
            bgBC.setAttribute('rx', '2'); bgBC.setAttribute('fill', '#ffffff');
            bgBC.setAttribute('stroke', '#999'); bgBC.setAttribute('stroke-width', '0.5');
            gbc.appendChild(giveTitle(bgBC, 'Cut this box back to the line limit'));
            gbc.setAttribute('data-note-btn', 'truncate-bottom');
            gbc.appendChild(drawnTriangle(cx, cy, contractW, contractH, true));
            bgBC.addEventListener('click', function(ev) { ev.stopPropagation(); keepPlace(onTruncate, ev); });
            bgBC.addEventListener('dblclick', function(ev) { ev.stopPropagation(); ev.preventDefault(); });
            buttons.push(gbc);
        }

        packTopRight();

        // Hover detection via the note's own SVG elements (paths = background, texts = content).
        // This avoids an overlay rect that would block native text selection.
        var _noteHideTimeout;
        function _noteShowButtons() {
            clearTimeout(_noteHideTimeout);
            // Lazy JSON-eligibility check on the note's first hover — never a
            // per-render sweep. The verdict is cached per original note index
            // on the owner container (inside formatInfo.checkEligible).
            if (formatBtn) {
                if (formatBtn._eligible === undefined) formatBtn._eligible = formatInfo.checkEligible();
                formatBtn.style.display = formatBtn._eligible ? '' : 'none';
            }
            // Widening only does something for a note whose text actually wraps. Painted rows vs
            // source lines is an exact wrapping signal and survives both shapes that could break it:
            // a blank line paints its own whitespace-only <text> row, and each grey header line
            // paints one row.
            if (widthBtn) {
                if (widthBtn._eligible === undefined) widthBtn._eligible = appearanceInfo.canWiden();
                widthBtn.style.display = widthBtn._eligible ? '' : 'none';
            }
            // For tall notes, the top-right cluster follows the visible part of the note, so it is not scrolled off; a boxed
            // note's stays in its top row, clear of the box's scrollbar (5.4.0).
            var dy;
            if (bbox.height > 500 && !boxed && svg.getScreenCTM) {
                try {
                    var ctm = svg.getScreenCTM();
                    if (ctm) {
                        var noteScreenTop = bbox.y * ctm.d + ctm.f;
                        var visTop = Math.max(0, noteScreenTop);
                        var visSvgY = (visTop - ctm.f) / ctm.d;
                        var btnY = Math.max(bbox.y + pad, Math.min(visSvgY + pad, bbox.y + bbox.height - topSize * 2 - pad));
                        dy = btnY - (bbox.y + pad);
                    }
                } catch(e) {}
            }
            packTopRight(dy);
            buttons.forEach(function(b) { if (b.style.display !== 'none') { b.style.opacity = '1'; b.style.pointerEvents = ''; } });
        }
        // A hidden button takes no click (5.4.0): an invisible Fold or Cut over a payload's box took the click meant for it.
        function _noteScheduleHide() {
            _noteHideTimeout = setTimeout(function() {
                buttons.forEach(function(b) { b.style.opacity = '0'; b.style.pointerEvents = 'none'; });
            }, 300);
        }

        // Note background paths: hover detection + dblclick to cycle state
        if (grp) {
            grp.paths.forEach(function(p) {
                p.addEventListener('mouseenter', _noteShowButtons);
                p.addEventListener('mouseleave', _noteScheduleHide);
                p.addEventListener('dblclick', function(ev) {
                    ev.stopPropagation(); ev.preventDefault(); keepPlace(onCycle, ev);
                });
            });
            // Note text elements: hover detection only (dblclick selects word naturally)
            grp.texts.forEach(function(t) {
                t.addEventListener('mouseenter', _noteShowButtons);
                t.addEventListener('mouseleave', _noteScheduleHide);
            });
        }

        buttons.forEach(function(b) {
            b.addEventListener('mouseenter', _noteShowButtons);
            b.addEventListener('mouseleave', _noteScheduleHide);
        });

        // Tooltip for collapsed notes
        if (state === 'collapsed' && contentLines && grp && grp.paths.length > 0) {
            var tipLines = contentLines.map(function(l) {
                return l.replace(NOTE_HEADER_TAG_INDENTED, '').replace(NOTE_KEY_LINE_INDENTED, '$1Key ');
            });
            // Read like Copy box text: the width bound's breaks joined first, then the escapes decoded (§12.5).
            var tipText = decodeNoteEscapes(rejoinWrappedNoteLines(tipLines.join('\n'))).trim();
            if (tipText) {
                var displayLines = tipText.split('\n');
                var tipLimit = (container && container._truncateLines) || window._truncateLines;
                if (displayLines.length > tipLimit) {
                    tipText = displayLines.slice(0, tipLimit).join('\n') + '\n...';
                }
                var titleEl = document.createElementNS(SVGNS, 'title');
                titleEl.textContent = tipText;
                grp.paths[0].appendChild(titleEl);
            }
        }

        // Transparent hover-detection rect covering the note bounding box.
        // This ensures mouseenter/mouseleave fire reliably even when other
        // SVG elements (arrows, lifeline labels) overlap the note area.
        // Inserted inside mainG BEFORE the note's path elements so that
        // text elements (which follow paths in SVG order) remain on top
        // and native text selection is preserved.
        var hoverRect = document.createElementNS(SVGNS, 'rect');
        hoverRect.setAttribute('x', bbox.x);
        hoverRect.setAttribute('y', bbox.y);
        hoverRect.setAttribute('width', bbox.width);
        hoverRect.setAttribute('height', bbox.height);
        hoverRect.setAttribute('fill', 'transparent');
        hoverRect.setAttribute('stroke', 'none');
        hoverRect.setAttribute('class', 'note-hover-rect');
        hoverRect.style.pointerEvents = 'all';
        hoverRect._noteOriginal = grp.paths[0] && grp.paths[0]._noteIndices ? grp.paths[0]._noteIndices.original : null;
        hoverRect.addEventListener('mouseenter', _noteShowButtons);
        hoverRect.addEventListener('mouseleave', _noteScheduleHide);
        hoverRect.addEventListener('dblclick', function(ev) {
            ev.stopPropagation(); ev.preventDefault(); keepPlace(onCycle, ev);
        });
        grp.paths[0].parentNode.insertBefore(hoverRect, grp.paths[0]);

        // Insert buttons on top (after hoverRect so they receive clicks), taking none until shown
        buttons.forEach(function(b) { b.style.pointerEvents = 'none'; svg.appendChild(b); });
        if (grp) grp._noteHover = { show: _noteShowButtons, hide: _noteScheduleHide };
    }

    // ── Fragment note indexing ──────────────────────────────────────────
    // Note state lives on the owner container keyed by ORIGINAL-source note
    // index, so every fragment must translate its local block indices. When
    // chunkLargeNotes splits one oversized note across fragments, the
    // continuation block that OPENS a later fragment is the TAIL of the last
    // note counted in the preceding fragments (original index offset - 1),
    // not a new note. The hover buttons and the context menu must agree on
    // this arithmetic, so it lives here and is exposed as
    // window._computeGlobalNoteIndex.
    function isContinuationBlock(block) {
        return !!(block && block.contentLines && block.contentLines[0] &&
            block.contentLines[0].indexOf('Continued From Previous Diagram') >= 0);
    }

    // Returns { offset, map } for a .puml-fragment. offset = original notes
    // fully accounted for by preceding sibling fragments (a sibling's leading
    // continuation chunk re-counts a note, so it is subtracted). map is set
    // only when this fragment opens with a continuation chunk: original note
    // index per fragment-local block index.
    function computeFragmentNoteIndexing(owner, fragEl) {
        var offset = 0;
        var fragIdx = parseInt(fragEl.dataset.fragment || '0', 10);
        var siblings = owner.querySelectorAll('.puml-fragment');
        for (var fi = 0; fi < fragIdx && fi < siblings.length; fi++) {
            var sibSource = siblings[fi].getAttribute('data-plantuml');
            if (!sibSource) continue;
            var sibNotes = parseNoteBlocks(sibSource);
            var sibCount = sibNotes.length;
            if (sibCount > 0 && isContinuationBlock(sibNotes[0])) sibCount--;
            offset += sibCount;
        }
        var map = null;
        var fragSource = fragEl.getAttribute('data-plantuml');
        var fragNotes = fragSource ? parseNoteBlocks(fragSource) : [];
        if (fragNotes.length > 0 && isContinuationBlock(fragNotes[0])) {
            map = [Math.max(0, offset - 1)];
            for (var fci = 1; fci < fragNotes.length; fci++) map.push(offset + fci - 1);
        }
        return { offset: offset, map: map };
    }

    function computeGlobalNoteIndex(owner, fragEl, localIdx) {
        if (!fragEl || fragEl === owner || !fragEl.classList ||
            !fragEl.classList.contains('puml-fragment')) return localIdx;
        var indexing = computeFragmentNoteIndexing(owner, fragEl);
        return indexing.map && localIdx < indexing.map.length
            ? indexing.map[localIdx]
            : localIdx + indexing.offset;
    }

    function makeNotesCollapsible(container) {
        var svg = container.querySelector('svg');
        if (!svg) return;

        // Remove existing toggle icons and hover rects from previous renders, and the scroll boxes (5.4.0)
        svg.querySelectorAll('.note-toggle-icon').forEach(function(el) { el.remove(); });
        svg.querySelectorAll('.note-hover-rect').forEach(function(el) { el.remove(); });
        svg.querySelectorAll('.note-scroll-frame').forEach(function(el) { el.remove(); });
        svg.querySelectorAll('.note-scroll-under').forEach(function(el) { el.classList.remove('note-scroll-under'); });

        // Resolve the owner container (the .plantuml-browser parent for fragments)
        var owner = container.classList.contains('puml-fragment') ? container.parentElement : container;
        var fragSource = container.getAttribute('data-plantuml');
        var ownerSource = owner._noteOriginalSource || owner.getAttribute('data-plantuml');
        // For fragments, use the fragment's own source for SVG note detection
        var source = fragSource || ownerSource;
        if (!source) return;
        if (!owner._noteOriginalSource) owner._noteOriginalSource = ownerSource || source;

        // Parse notes from the fragment's source (for SVG matching)
        var fragNoteBlocks = parseNoteBlocks(source);
        // Parse notes from the owner's full source (for global indexing)
        var ownerNoteBlocks = parseNoteBlocks(owner._noteOriginalSource);
        if (fragNoteBlocks.length === 0) return;
        if (!owner._noteSteps) owner._noteSteps = {};

        // For fragments, compute the global note index offset and mapping.
        // When chunkLargeNotes splits a note across fragments, the continuation
        // block that opens a later fragment maps back to the note it continues
        // (original index offset - 1), not to a new sequential index.
        var noteIndexOffset = 0;
        var fragContinuationMap = null;
        if (container.classList.contains('puml-fragment')) {
            var fragIndexing = computeFragmentNoteIndexing(owner, container);
            noteIndexOffset = fragIndexing.offset;
            fragContinuationMap = fragIndexing.map;
        }

        // Use fragment's note blocks for SVG matching, owner for state
        var noteBlocks = fragNoteBlocks;
        // Propagate truncateLines from owner
        if (!container._truncateLines) container._truncateLines = owner._truncateLines || window._truncateLines;

        // Map filtered note indices → original-source note indices.
        // When filters (database/step/assertion) remove notes, the
        // rendered source has fewer notes than the original.  Button
        // callbacks must reference original indices so setNoteState
        // and buildSourceWithNoteStates stay aligned.
        var filteredToOrigMap = null;
        if (owner._noteOriginalSource && ownerNoteBlocks.length > 0) {
            var cleanFilt = applyFilters(owner._noteOriginalSource, owner);
            var cleanFiltNotes = parseNoteBlocks(cleanFilt);
            if (cleanFiltNotes.length < ownerNoteBlocks.length && cleanFiltNotes.length > 0) {
                var _map = [];
                var _oi = 0;
                for (var _fi = 0; _fi < cleanFiltNotes.length && _oi < ownerNoteBlocks.length; _fi++) {
                    var _fc = cleanFiltNotes[_fi].contentLines.join('\n');
                    while (_oi < ownerNoteBlocks.length) {
                        if (ownerNoteBlocks[_oi].contentLines.join('\n') === _fc) {
                            _map.push(_oi);
                            _oi++;
                            break;
                        }
                        _oi++;
                    }
                }
                if (_map.length === cleanFiltNotes.length) filteredToOrigMap = _map;
            }
        }

        var noteGroups = findNoteGroups(svg);
        // A note drawn before keeps no indices, and no box waiting to be made, from an earlier pass over these elements.
        noteGroups.forEach(function(g) { if (g.paths[0]) { g.paths[0]._noteIndices = null; unwatchScrollBox(g.paths[0]); } });
        // the records of the boxes this picture was drawn with (installNoteScroll)
        var scroll = owner._noteScrollDrawn;

        // Safety net: if more SVG groups were detected than note blocks exist,
        // filter to only groups whose fill matches the expected note count.
        // When multiple fills have the matching count, prefer the one whose
        // groups appear latest in the DOM (notes always come after participants
        // and partitions in PlantUML sequence diagram SVGs).
        if (noteGroups.length > noteBlocks.length && noteBlocks.length > 0) {
            var fillMap = {};
            noteGroups.forEach(function(g, idx) {
                var f = (g.paths[0].getAttribute('fill') || '').toLowerCase();
                if (!fillMap[f]) fillMap[f] = { groups: [], lastIdx: idx };
                fillMap[f].groups.push(g);
                fillMap[f].lastIdx = idx;
            });
            var bestFill = null;
            var bestLastIdx = -1;
            for (var f in fillMap) {
                if (fillMap[f].groups.length === noteBlocks.length) {
                    if (fillMap[f].lastIdx > bestLastIdx) {
                        bestLastIdx = fillMap[f].lastIdx;
                        bestFill = f;
                    }
                }
            }
            if (bestFill) {
                noteGroups = fillMap[bestFill].groups;
            } else {
                // Fallback: no single fill color has the matching count.
                // Use positional heuristic — notes appear after participants/partitions
                // in PlantUML SVGs, so take the last N groups. Validate by checking
                // that each candidate group's text matches its source note content.
                var candidate = noteGroups.slice(-noteBlocks.length);
                var validated = true;
                for (var ci = 0; ci < candidate.length && validated; ci++) {
                    var grpText = candidate[ci].texts.map(function(t) {
                        return t.textContent.trim();
                    }).join(' ').trim();
                    var srcText = noteBlocks[ci].contentLines.map(function(l) {
                        return l.replace(/<[^>]*>/g, '').trim();
                    }).filter(function(l) { return l; }).join(' ').trim();
                    // Check if at least part of the source text appears in the SVG text
                    if (srcText && grpText) {
                        var srcStart = srcText.substring(0, Math.min(20, srcText.length));
                        if (grpText.indexOf(srcStart) < 0 && srcStart.indexOf(grpText.substring(0, Math.min(20, grpText.length))) < 0) {
                            validated = false;
                        }
                    }
                }
                if (validated) {
                    noteGroups = candidate;
                }
                // If validation fails, leave noteGroups as-is; the loop count
                // will be clamped to min(noteGroups, noteBlocks) preventing overflow.
            }
        }

        // Build index mapping: when some notes are empty in the rendered SVG
        // (e.g. header-only notes with headers hidden, or collapsed all-gray notes),
        // the SVG has fewer groups than source blocks. Map each SVG group to the
        // correct source block index by computing which blocks are visible.
        var sourceIndexMap = null;
        if (noteGroups.length < noteBlocks.length) {
            sourceIndexMap = [];
            for (var si = 0; si < noteBlocks.length; si++) {
                var sGlobalIdx = fragContinuationMap ? (si < fragContinuationMap.length ? fragContinuationMap[si] : si + noteIndexOffset) : si + noteIndexOffset;
                // A note's state is kept under its index in the original source, which a filter moves it away from.
                if (filteredToOrigMap && sGlobalIdx < filteredToOrigMap.length) sGlobalIdx = filteredToOrigMap[sGlobalIdx];
                var sStep = owner._noteSteps[sGlobalIdx] || 0;
                var sState = noteStepState(sStep);
                var noteEmpty = false;
                if (sState === 'collapsed') {
                    var prev = getNotePreview(noteBlocks[si].contentLines);
                    if (!prev) noteEmpty = true;
                } else if (owner._headersHidden) {
                    var hasVisible = false;
                    var afterGrayLine = false;
                    for (var li = 0; li < noteBlocks[si].contentLines.length; li++) {
                        var cl = noteBlocks[si].contentLines[li].trim();
                        if (NOTE_HEADER_TAG.test(cl)) { afterGrayLine = true; continue; }
                        if (afterGrayLine && cl === '') continue;
                        afterGrayLine = false;
                        hasVisible = true;
                        break;
                    }
                    if (!hasVisible) noteEmpty = true;
                }
                if (!noteEmpty) sourceIndexMap.push(si);
            }
        }

        var loopCount = sourceIndexMap
            ? Math.min(noteGroups.length, sourceIndexMap.length)
            : Math.min(noteGroups.length, noteBlocks.length);

        // Every note's box is read before any note's buttons are written: a write between two reads made the browser lay
        // the whole picture out again for each note.
        var noteBoxes = [];
        for (var bi = 0; bi < loopCount; bi++) noteBoxes.push(getNoteBBox(noteGroups[bi]));

        for (var ni = 0; ni < loopCount; ni++) {
            (function(svgIdx, localIdx) {
                var globalFilteredIdx = fragContinuationMap
                    ? (localIdx < fragContinuationMap.length ? fragContinuationMap[localIdx] : localIdx + noteIndexOffset)
                    : localIdx + noteIndexOffset;
                var globalIdx = filteredToOrigMap ? (globalFilteredIdx < filteredToOrigMap.length ? filteredToOrigMap[globalFilteredIdx] : globalFilteredIdx) : globalFilteredIdx;
                var grp = noteGroups[svgIdx];
                // The context menu reads the note it was opened on by these, so the menu and the note's buttons
                // read one note: its index in the original source, which keys its state, and its block in the
                // source it was drawn from.
                grp.paths[0]._noteIndices = { original: globalIdx, drawn: localIdx };
                var bbox = noteBoxes[svgIdx];
                var step = owner._noteSteps[globalIdx] || 0;
                var rawContentLines = ownerNoteBlocks[globalIdx]
                    ? ownerNoteBlocks[globalIdx].contentLines
                    : (noteBlocks[localIdx] ? noteBlocks[localIdx].contentLines : []);
                // Content lines in the note's ACTIVE format (original JSON, or
                // swapped YAML) — so isLongNote counts what is displayed.
                var origContentLines = activeNoteContentLines(owner, globalIdx, rawContentLines);
                // JSON ⇄ YAML format toggle wiring: eligibility (reconstruct +
                // JSON.parse) is computed lazily on the note's first hover and
                // cached per original note index; the emitted YAML lines are
                // cached on first toggle.
                var formatInfo = {
                    format: (owner._noteFormats && owner._noteFormats[globalIdx]) || 'json',
                    checkEligible: function() {
                        return ensureNoteFormatEligible(owner, globalIdx, rawContentLines);
                    },
                    onToggle: function() {
                        var cur = (owner._noteFormats && owner._noteFormats[globalIdx]) || 'json';
                        var next = cur === 'yaml' ? 'json' : 'yaml';
                        if (next === 'yaml') {
                            if (!ensureNoteFormatEligible(owner, globalIdx, rawContentLines)) return;
                            if (!ensureNoteYamlLines(owner, globalIdx)) return;
                        }
                        setNoteFormat(owner, globalIdx, next);
                    }
                };
                var record = scroll && scroll.records && scroll.records[globalIdx];
                var appearanceInfo = {
                    width: noteWidthOf(owner, globalIdx),
                    canWiden: function() {
                        // An already-widened note always keeps its button: that is the only way back.
                        if (noteWidthOf(owner, globalIdx) === 'full') return true;
                        // before its box is made, by what the cap measured of its lines
                        if (record) return grp._noteScrollFrame ? scrollBoxWraps(grp._noteScrollFrame) : !!record.wraps;
                        var sourceLines = noteBlocks[localIdx] ? noteBlocks[localIdx].contentLines.length : 0;
                        return sourceLines > 0 && paintedRowCount(grp) > sourceLines;
                    },
                    onToggleWidth: function() {
                        var next = noteWidthOf(owner, globalIdx) === 'full' ? 'default' : 'full';
                        setNoteWidth(owner, globalIdx, next, getNoteBBox(grp).width);
                    }
                };
                // Continuation notes are always "long" — they're chunks of a
                // larger note, and expand should reveal the full original content.
                var forceIsLong = !!(fragContinuationMap && localIdx === 0);
                // Short notes only have steps 0 (collapsed) and 2 (expanded)
                if (!forceIsLong && !isLongNote(origContentLines, container._truncateLines, owner._headersHidden) && step === 1) step = 2;
                createNoteButtons(svg, bbox, step,
                    function() {
                        var long = forceIsLong || isLongNote(origContentLines, container._truncateLines, owner._headersHidden);
                        var curStep = owner._noteSteps[globalIdx] || 0;
                        setNoteState(owner, globalIdx, (long && curStep === 0) ? 1 : 2);
                    },
                    function() { setNoteState(owner, globalIdx, 0); },
                    function() { setNoteState(owner, globalIdx, 1); },
                    function() {
                        var curStep = owner._noteSteps[globalIdx] || 0;
                        var long = forceIsLong || isLongNote(origContentLines, container._truncateLines, owner._headersHidden);
                        var nextStep;
                        if (curStep === 2) nextStep = long ? 1 : 0;
                        else if (curStep === 1) nextStep = 0;
                        else nextStep = long ? 1 : 2;
                        setNoteState(owner, globalIdx, nextStep);
                    },
                    origContentLines, grp, container, forceIsLong, formatInfo, appearanceInfo, !!record);
                if (record) {
                    var drawnMeta = noteBlocks[localIdx].contentLines.slice(0, record.metaLines);
                    // true once there is nothing more to do: a box made, or a picture gone
                    watchScrollBox(grp.paths[0], function() {
                        if (!grp.paths[0].isConnected) return true;
                        var frame = makeScrollBox(owner, grp, record, globalIdx, drawnMeta);
                        // the note's buttons show over its box as over the rest of it
                        if (frame && grp._noteHover) {
                            frame.addEventListener('mouseenter', grp._noteHover.show);
                            frame.addEventListener('mouseleave', grp._noteHover.hide);
                        }
                        return !!frame;
                    });
                }
            })(ni, sourceIndexMap ? sourceIndexMap[ni] : ni);
        }

        refineNoteWidth(owner);
    }

    // Widening a note is not exactly linear: a `note left` pushes the participants right, which
    // moves the arrow labels drawn over the shifted lifelines, and widening both notes of a call
    // can grow the picture by more than the width given. A correction pass assumes one pixel of
    // picture per pixel of note; one that still misses the column takes a second and last pass,
    // which divides the miss by the change the first one measured (5.2.4). The flag is cleared
    // before the retry can set it again. The flag, the width and the redraw are the diagram's, not
    // a part's (a diagram drawn in parts decorates each part), and a pass due while a drawing is in
    // flight waits for it to end: a report's first drawing decorates a diagram before its own
    // drawing stops counting (5.2.4). So does one due while the diagram waits for a redraw of its
    // own, whose picture is the one to measure (SEARCH_PLAN: a note's width is drawn by the queue).
    var REFINE_WAIT_MS = 100, REFINE_WAIT_TRIES = 1200;
    function refineWaits(owner) {
        return owner._noteRendering || window._plantumlRendering || owner._kQueued > 0 || owner._kBatched > 0;
    }
    function refineNoteWidth(owner) {
        if (!owner._refineNoteWidth) return;
        if (refineWaits(owner)) {
            if (!owner._refineWaiting) {
                owner._refineWaiting = 0;
                // the pass draws the diagram again as part of what a control did: a place the control took is held for
                // it (context-menu-script.js, #227)
                var place = window.kronikol_readingPlace;
                if (place) place.start();
                (function wait() {
                    if (!owner._refineNoteWidth || ++owner._refineWaiting > REFINE_WAIT_TRIES) {
                        owner._refineWaiting = 0;
                        if (place) place.end();
                        return;
                    }
                    if (refineWaits(owner)) { setTimeout(wait, REFINE_WAIT_MS); return; }
                    owner._refineWaiting = 0;
                    refineNoteWidth(owner);
                    if (place) place.end();
                })();
            }
            return;
        }
        owner._refineNoteWidth = false;
        var previous = owner._refinePrevious;
        owner._refinePrevious = null;
        var refDrawn = drawnDiagramWidth(owner);
        var refInner = containerInnerWidth(owner);
        if (refDrawn > 0 && refInner > 0 && Math.abs(refInner - refDrawn) > 24) {
            var px = owner._noteWidthPx || FALLBACK_NOTE_WIDTH_PX;
            var slope = previous && px !== previous.px ? (refDrawn - previous.drawn) / (px - previous.px) : 1;
            if (!(slope > 0.25 && slope < 4)) slope = 1;
            var refined = clampNoteWidth(px + (refInner - refDrawn) / slope);
            if (refined !== owner._noteWidthPx) {
                owner._noteWidthPx = refined;
                if (!previous) {
                    owner._refinePrevious = { px: px, drawn: refDrawn };
                    owner._refineNoteWidth = true;
                }
                redrawNote(owner, function() { owner._refinePrevious = null; owner._refineNoteWidth = false; });
            }
        }
    }

    // ── Note payload JSON ⇄ YAML format toggle (NOTE_YAML_TOGGLE_PLAN.md) ────
    // The JSON is recovered from the note text in the browser by reversing the
    // generation-time transforms, gated by JSON.parse; YAML is emitted from the
    // reconstructed TEXT's tokens (never from the parsed value) so int64s
    // beyond 2^53, duplicate keys and integer-like key order survive verbatim.

    function endsInsideJsonString(line) {
        var inStr = false;
        for (var i = 0; i < line.length; i++) {
            var c = line.charAt(i);
            if (inStr) {
                if (c === '\\') i++;
                else if (c === '"') inStr = false;
            } else if (c === '"') inStr = true;
        }
        return inStr;
    }

    // A database response capped at MaxResponseRows is not a cut payload: it is
    // a COMPLETE JSON document with a one-line footnote after it, which the
    // generator keeps on its own line (3.0.83). The footnote is not JSON, so it
    // has to come off before reconstructNoteJson's gate and go back on under the
    // emitted YAML — dropping it would show a two-row list as if it were the
    // whole result. Deliberately narrow: only the generator's own wordings, only
    // as the LAST payload line, so a real payload line is never eaten.
    var capFootnoteRegex = /^\.\.\. \(\d+ more(?: (?:rows|documents) not shown)?\)$/;

    function splitNoteCapFootnote(contentLines) {
        if (!contentLines || contentLines.length < 2) return { lines: contentLines, footnote: null };
        var last = contentLines.length - 1;
        while (last > 0 && contentLines[last].trim() === '') last--;
        if (!capFootnoteRegex.test(contentLines[last].trim())) return { lines: contentLines, footnote: null };
        return { lines: contentLines.slice(0, last), footnote: contentLines[last] };
    }

    // Recovers the original JSON of a note payload by reversing the generation
    // pipeline's transforms in reverse application order: gray headers dropped,
    // focus markup stripped, creole escapes removed, wrap breaks re-joined.
    // (Backslash bytes are verbatim since 3.0.62 — block notes render them
    // literally, so the generator no longer doubles them and nothing is halved
    // here.) Gated by JSON.parse — a note whose text can't be reconstructed
    // into valid JSON simply never becomes YAML-eligible (this excludes
    // capture-truncated prefixes, GraphQL/form/plain-text/binary bodies and
    // server-side continuation chunks for free).
    function reconstructNoteJson(contentLines) {
        if (!contentLines || contentLines.length === 0) return null;
        var payload = [];
        var afterGray = false;
        for (var i = 0; i < contentLines.length; i++) {
            var trimmed = contentLines[i].trim();
            if (isNoteMetaLine(trimmed)) { afterGray = true; continue; }
            if (afterGray && trimmed === '') continue;
            afterGray = false;
            payload.push(contentLines[i]);
        }
        if (payload.length === 0) return null;
        var text = payload.join('\n');
        // Undo the width budget's breaks FIRST, while the creole escaping is still intact: the
        // unescape below would turn a payload's own escaped `<U+200B>` text into a bare marker and this pass
        // would then eat a real newline.
        text = rejoinWrappedNoteLines(text);
        // Strip focus emphasis markup. A literal '<' in the payload was
        // ~-escaped by the creole escaper, so any unescaped tag here is
        // provably Kronikol's own — protect ~< sequences, drop the rest.
        text = text.split('~<').map(function(seg) {
            return seg.replace(/<\/?(?:b|i|u|color(?::[^>]*)?|back(?::[^>]*)?)>/g, '');
        }).join('~<');
        // Reverse EscapeCreoleMarkup: drop the ~ before each protected char and
        // decode the code points. A payload's own '~' is a code point from
        // 3.30.1. In a source written before, a payload LITERAL '~' directly
        // before one of these characters is indistinguishable from an escape
        // and reconstructs one character off (accepted); if the result still
        // parses the YAML view can show subtly wrong bytes.
        text = decodeNoteEscapes(text);
        // FALLBACK for reports generated before the breaks were marked: JSON forbids raw newlines
        // inside string literals, so a line ending while a string is open is provably a wrap break —
        // join it with the next line (the wrap inserted only the newline). Marked reports have
        // nothing left for this pass to find, and it only ever reached breaks that landed inside a
        // string, which is why the marker replaced it rather than joining it.
        var lines = text.split('\n');
        var joined = [];
        for (var li = 0; li < lines.length; li++) {
            var cur = lines[li];
            while (endsInsideJsonString(cur) && li + 1 < lines.length) {
                li++;
                cur += lines[li];
            }
            joined.push(cur);
        }
        var candidate = joined.join('\n');
        try { JSON.parse(candidate); } catch (e) { return null; }
        return candidate;
    }

    function tokenizeJson(text) {
        var tokens = [];
        var i = 0;
        var n = text.length;
        while (i < n) {
            var c = text.charAt(i);
            if (c === ' ' || c === '\t' || c === '\n' || c === '\r') { i++; continue; }
            if (c === '{' || c === '}' || c === '[' || c === ']' || c === ':' || c === ',') {
                tokens.push({ kind: c });
                i++;
                continue;
            }
            if (c === '"') {
                var start = i;
                i++;
                while (i < n) {
                    if (text.charAt(i) === '\\') i += 2;
                    else if (text.charAt(i) === '"') { i++; break; }
                    else i++;
                }
                var raw = text.slice(start, i);
                tokens.push({ kind: 'string', raw: raw, value: JSON.parse(raw) });
                continue;
            }
            // number / true / false / null — keep the raw run verbatim
            var litStart = i;
            while (i < n && !/[\s,\]\}:]/.test(text.charAt(i))) i++;
            tokens.push({ kind: 'literal', raw: text.slice(litStart, i) });
        }
        return tokens;
    }

    function yamlPad(count) {
        var s = '';
        for (var i = 0; i < count; i++) s += ' ';
        return s;
    }

    // Conservative: anything that could be misread by a YAML parser (or read
    // as a different type than the JSON string it came from) gets quoted.
    function isPlainYamlScalar(s) {
        if (s === '') return false;
        if (/^\s|\s$/.test(s)) return false;
        if (/[\x00-\x1f\x7f]/.test(s)) return false;
        if (/[:#]/.test(s)) return false;
        if (/^[-?,\[\]{}&*!|>'"%@`]/.test(s)) return false;
        if (/^(?:true|false|null|yes|no|on|off|~)$/i.test(s)) return false;
        if (/^[-+]?(?:\d|\.\d)/.test(s)) return false;
        return true;
    }

    // Double-quoted YAML scalar. JSON \uXXXX escapes were already decoded to
    // their characters by the tokenizer (deliberate readability choice, same
    // spirit as UnsafeRelaxedJsonEscaping on the generation side); only what
    // YAML requires is re-escaped.
    function yamlQuote(value) {
        var out = '"';
        for (var i = 0; i < value.length; i++) {
            var c = value.charAt(i);
            var code = value.charCodeAt(i);
            if (c === '\\') out += '\\\\';
            else if (c === '"') out += '\\"';
            else if (c === '\n') out += '\\n';
            else if (c === '\r') out += '\\r';
            else if (c === '\t') out += '\\t';
            else if (code < 0x20 || code === 0x7f) out += '\\x' + (code < 16 ? '0' : '') + code.toString(16);
            else out += c;
        }
        return out + '"';
    }

    function hasOverlongRunAfterEscape(line) {
        var esc = escapeNoteLine(line);
        var run = 0;
        for (var i = 0; i < esc.length; i++) {
            var c = esc.charAt(i);
            if (c === ' ' || c === '\t') run = 0;
            else if (++run > 120) return true;
        }
        return false;
    }

    // String value → its YAML form: {text} for a single-line scalar, or
    // {header, content} for a literal block scalar. Strings a block scalar
    // can't faithfully represent (control chars, overlong unbreakable runs —
    // which could never be wrapped without changing the string's meaning)
    // take the double-quoted fallback, which is never worse than today's
    // JSON view.
    //
    // Two classes of invisible bytes are knowingly traded away from the
    // DISPLAY of multiline strings so the block scalar wins (the JSON view
    // stays exact, and quoted fallbacks always show the original bytes):
    //
    // - CRLF breaks (every Windows-captured payload): when EVERY break is
    //   exactly \r\n the \r's are dropped. Mixed or lone \r keeps the exact
    //   quoted form (a block scalar could not show which break was which) —
    //   except LEADING bare \n's ("\n" + query BigQuery-style bodies): those
    //   render as empty lines either way, so only breaks after the first
    //   non-newline character must be uniform.
    // - ASCII space/tab runs before a break, and an all-whitespace tail
    //   after the final break (SQL from raw/verbatim strings routinely has
    //   both): the SVG renders them as nothing, so they are stripped rather
    //   than forcing the quoted fallback. Single-line strings are never
    //   normalised, and only ASCII space/tab is stripped (not NBSP etc.).
    function formatYamlString(value, inSeq) {
        var display = value;
        if (value.indexOf('\r') >= 0 && !/\r(?!\n)/.test(value)
            && !/(^|[^\r])\n/.test(value.replace(/^\n+/, '')))
            display = value.replace(/\r\n/g, '\n');
        if (display.indexOf('\n') < 0)
            return { text: isPlainYamlScalar(value) ? value : yamlQuote(value) };
        display = display.replace(/[ \t]+(?=\n)/g, '').replace(/[ \t]+$/, '');
        var endsWithNewline = display.charAt(display.length - 1) === '\n';
        var blockLines = display.split('\n');
        if (endsWithNewline) blockLines.pop();
        // A leading \n (SQL from raw strings / heredocs routinely starts with
        // one) is representable as empty line(s) opening the block scalar;
        // YAML anchors block indentation on the first NON-empty line, so that
        // line drives the indicator below — and a string with no non-empty
        // line at all has nothing to anchor on and stays quoted.
        var firstContent = 0;
        while (firstContent < blockLines.length && blockLines[firstContent] === '') firstContent++;
        var eligible = !/[\x00-\x09\x0b-\x1f\x7f]/.test(display)
            && firstContent < blockLines.length
            && !(endsWithNewline && /\n$/.test(display.slice(0, -1)));
        if (eligible) {
            for (var i = 0; i < blockLines.length; i++) {
                if (hasOverlongRunAfterEscape(blockLines[i])) { eligible = false; break; }
            }
        }
        var needsIndicator = eligible && blockLines[firstContent].charAt(0) === ' ';
        // The explicit indentation indicator counts from the parent node's
        // indent — fragile arithmetic inside sequence items, so fall back.
        if (needsIndicator && inSeq) eligible = false;
        if (!eligible) return { text: yamlQuote(value) };
        return {
            header: (needsIndicator ? '|2' : '|') + (endsWithNewline ? '' : '-'),
            content: blockLines
        };
    }

    function formatYamlKey(tok) {
        var v = tok.kind === 'string' ? tok.value : String(tok.raw);
        return isPlainYamlScalar(v) ? v : yamlQuote(v);
    }

    // Emits one JSON value as YAML lines at the given indent. `label` is the
    // text preceding the value ('' at top level, 'key:' for mapping entries,
    // '-' for sequence items — whose first nested line is merged onto the dash).
    function emitYamlValue(tokens, pos, indent, label, lines) {
        var tok = tokens[pos.i];
        var pre = yamlPad(indent) + (label ? label + ' ' : '');
        if (tok.kind === '{' || tok.kind === '[') {
            var close = tok.kind === '{' ? '}' : ']';
            pos.i++;
            if (tokens[pos.i] && tokens[pos.i].kind === close) {
                pos.i++;
                lines.push({ t: pre + (close === '}' ? '{}' : '[]') });
                return;
            }
            var childIndent = label ? indent + 2 : indent;
            if (label && label !== '-') lines.push({ t: yamlPad(indent) + label });
            var mergeAt = label === '-' ? lines.length : -1;
            while (true) {
                if (close === '}') {
                    var keyTok = tokens[pos.i];
                    pos.i += 2; // key and ':'
                    emitYamlValue(tokens, pos, childIndent, formatYamlKey(keyTok) + ':', lines);
                } else {
                    emitYamlValue(tokens, pos, childIndent, '-', lines);
                }
                if (tokens[pos.i] && tokens[pos.i].kind === ',') { pos.i++; continue; }
                pos.i++; // closing brace/bracket
                break;
            }
            if (mergeAt >= 0)
                lines[mergeAt].t = yamlPad(indent) + '- ' + lines[mergeAt].t.slice(indent + 2);
            return;
        }
        if (tok.kind === 'string') {
            pos.i++;
            var fmt = formatYamlString(tok.value, label === '-');
            if (fmt.header) {
                lines.push({ t: pre + fmt.header });
                for (var ci = 0; ci < fmt.content.length; ci++)
                    lines.push({
                        t: fmt.content[ci] === '' ? '' : yamlPad(indent + 2) + fmt.content[ci],
                        block: true
                    });
            } else {
                lines.push({ t: pre + fmt.text });
            }
            return;
        }
        // number / true / false / null — the raw JSON text, verbatim
        pos.i++;
        lines.push({ t: pre + tok.raw });
    }

    // Reconstructed JSON text → [{t: yamlLine, block: isBlockScalarContent}].
    function jsonTextToYamlLines(jsonText) {
        var tokens = tokenizeJson(jsonText);
        var pos = { i: 0 };
        var lines = [];
        emitYamlValue(tokens, pos, 0, '', lines);
        return lines;
    }

    // Conservative creole escape for client-built YAML lines: unconditionally
    // neutralise every doubled pair marker, leading bullet/heading and tag
    // start. Backslashes pass through verbatim — block notes render them
    // literally (same contract as the 3.0.62 generation side). Deliberately
    // dumber than the C# escaper — this source is transient render input,
    // never read by humans.
    // `<&` (an OpenIconic icon) and `<:` (an emoji) make the engine load a bundle the render worker
    // cannot, and `<$` (a sprite) drops the text: escaped like a tag, the generation side's rule
    // (PlantUmlCreator.EscapeLoaderMarkup).
    // What PlantUML's preprocessor and creole act on is written as a code point, <U+hhhh>, the generation
    // side's rules (PlantUmlCreator.EscapeCreoleMarkup, 3.30.1): a line-initial `'` (a comment), `/'`, `!`
    // (a directive), `@start`/`@end`, a whole-line `end note` or `{{`, a heading, a table row, a separator or
    // a rule; anywhere, a `%name(` call, a `<<…>>` pair and a literal `~`; a trailing backslash. A decimal
    // character reference is broken with a zero-width space instead: the engine decodes code points first.
    var NOTE_TERMINATOR = /^end\s*[rh]?note$/i;
    var EMBEDDED_DIAGRAM_OPENER = /^\{\{\w*$/;
    var CREOLE_LINE_MARKUP = /^(?:\|.*\||\.\.(?:.*\.\.)?|-{2,}|_{2,})$/;

    function codePoint(c) {
        return '<U+' + ('0000' + c.charCodeAt(0).toString(16).toUpperCase()).slice(-4) + '>';
    }

    function contentStartOf(line) {
        for (var i = 0; i < line.length; i++) {
            var ch = line.charAt(i);
            if (ch !== ' ' && ch !== '\t') return i;
        }
        return -1;
    }

    function oddTrailingBackslash(line) {
        var end = line.length > 0 && line.charAt(line.length - 1) === '\r' ? line.length - 1 : line.length;
        var run = 0;
        while (end - run - 1 >= 0 && line.charAt(end - run - 1) === '\\') run++;
        return run % 2 === 1 ? end - 1 : -1;
    }

    function lineStartEscape(line, at, creole) {
        var c = line.charAt(at);
        var rest = line.slice(at + 1);
        var trimmed = line.trim();
        if (NOTE_TERMINATOR.test(trimmed)) return codePoint(c);
        if (c === "'" || c === '!' || (c === '/' && rest.charAt(0) === "'")
            || (c === '@' && /^(?:start|end)/i.test(rest))
            || (c === '{' && EMBEDDED_DIAGRAM_OPENER.test(trimmed))) return codePoint(c);
        // `|_` opens a creole tree item, drawn without its marker (DIAGRAM_COLOURS_PLAN §12.5).
        return creole && (c === '=' || (c === '|' && rest.charAt(0) === '_') || CREOLE_LINE_MARKUP.test(trimmed)) ? codePoint(c) : null;
    }

    function opensGuillemets(line, at) {
        if (line.charAt(at + 1) !== '<') return false;
        if (/[A-Za-z\/#&:$]/.test(line.charAt(at + 2) || '')) return false;
        return line.indexOf('>>', at + 2) >= 0;
    }

    // Creole's escape. A backslash right before it takes the `~` with it on both engines, so a zero-width space
    // parts the two (the generator's AppendTilde, DIAGRAM_COLOURS_PLAN §12.5).
    function appendTilde(out) {
        return (out.charAt(out.length - 1) === '\\' ? out + NOTE_JOIN_MARKER : out) + '~';
    }

    function escapeNoteLine(line) {
        var out = '';
        var start = contentStartOf(line);
        var backslash = oddTrailingBackslash(line);
        for (var i = 0; i < line.length; i++) {
            var c = line.charAt(i);
            var isPair = '/*_-"['.indexOf(c) >= 0 && line.charAt(i + 1) === c;
            if (i === start && !isPair) {
                var head = lineStartEscape(line, i, true);
                if (head !== null) { out += head; continue; }
                if (c === '*' || c === '#') out = appendTilde(out);
            }
            if (isPair) { out = appendTilde(out) + c; out = appendTilde(out) + c; i++; continue; }
            // A lone carriage return ends the line for the Java engine; a captured <U+hhhh> is kept text with a zero-width
            // space after its `<`; a backslash before `t` would be drawn as a tab. As the generator writes them (§12.5).
            if (c === '\r' && i < line.length - 1) { out += codePoint(c); continue; }
            if (c === '<' && /^<U\+[0-9A-Fa-f]{4,6}>/.test(line.slice(i))) { out += codePoint(c) + NOTE_JOIN_MARKER; continue; }
            if (c === 't' && out.charAt(out.length - 1) === '\\') out += NOTE_JOIN_MARKER;
            if (i === backslash || c === '~'
                || (c === '%' && /^%[A-Za-z_][A-Za-z0-9_]*\(/.test(line.slice(i)))
                || (c === '<' && opensGuillemets(line, i))) { out += codePoint(c); continue; }
            if (c === '&' && /^&#[0-9]+;/.test(line.slice(i))) { out += '&' + NOTE_JOIN_MARKER; continue; }
            if (c === '<' && /[A-Za-z\/#&:$]/.test(line.charAt(i + 1) || '')) out = appendTilde(out);
            out += c;
        }
        return out;
    }

    // A line the width bound starts inside a run: escaped at its start the way escapeNoteLine escapes a
    // line's start. It is escaped text already, and a cut never splits a <…> nor strands a `~`.
    function escapeContinuationStart(line) {
        var at = contentStartOf(line);
        if (at < 0) return line;
        var head = lineStartEscape(line, at, true);
        if (head !== null) return line.slice(0, at) + head + line.slice(at + 1);
        var c = line.charAt(at);
        return c === '*' || c === '#' ? line.slice(0, at) + '~' + line.slice(at) : line;
    }

    // Exact inverse of escapeNoteLine, for the copy-text path: recovers the
    // DISPLAYED text of a client-built YAML line from its escaped splice form
    // (the note's data-plantuml holds the escaped lines; the reader sees them
    // with the ~ escapes consumed by PlantUML). Known narrow ambiguity
    // (accepted, same class as the reconstructor's): a YAML line whose text
    // LITERALLY contains ~X~X / ~< is indistinguishable from an escape — but
    // such a line can only arise from a payload that already contained those
    // sequences, where the JSON view is still exact.
    function unescapeNoteDisplayLine(line) {
        var out = '';
        var contentStarted = false;
        for (var i = 0; i < line.length; i++) {
            var c = line.charAt(i);
            if (c === '<') {
                // A code point (3.30.1) is the character it paints; a zero-width space paints nothing.
                var cpMatch = /^<U\+([0-9A-Fa-f]{4,6})>/.exec(line.slice(i));
                var cp = cpMatch ? parseInt(cpMatch[1], 16) : -1;
                if (cpMatch && !((cp >= 0xd800 && cp <= 0xdfff) || cp > 0x10ffff)) {
                    out += cp === 0x200b ? '' : String.fromCodePoint(cp);
                    i += cpMatch[0].length - 1;
                    contentStarted = true;
                    continue;
                }
            }
            if (c === '~') {
                var n = line.charAt(i + 1) || '';
                if ('/*_-"['.indexOf(n) >= 0 && line.charAt(i + 2) === '~' && line.charAt(i + 3) === n) {
                    out += n + n;
                    i += 3;
                    contentStarted = true;
                    continue;
                }
                if (n === '<' && /[A-Za-z\/#&:$]/.test(line.charAt(i + 2) || '')) {
                    out += '<';
                    i += 1;
                    contentStarted = true;
                    continue;
                }
                if (!contentStarted && (n === '*' || n === '#' || n === '=')) {
                    out += n;
                    i += 1;
                    contentStarted = true;
                    continue;
                }
            }
            if (c !== ' ' && c !== '\t') contentStarted = true;
            out += c;
        }
        return out;
    }

    // Breaks whitespace-free runs over 120 chars with plain newlines (the
    // same contract as the C# WrapUnbreakableRuns), never inside a <…> (a
    // code point or a tag), never stranding a ~ from the character it
    // protects and never cutting right after a backslash (which would
    // visually split an escape like \n across lines). Each line a cut starts
    // has its start escaped (3.30.1): a quote there would make it a comment.
    function wrapNoteLongRuns(line) {
        if (!/\S{121}/.test(line)) return line;
        var out = '';
        var run = '';
        function flushRun() {
            while (run.length > 120) {
                var cut = 120;
                var open = run.lastIndexOf('<', cut - 1);
                if (open > 0 && run.indexOf('>', open) >= cut) cut = open;
                // Never between the two halves of a character written as two code units (an emoji, say): each half
                // alone draws as U+FFFD (the C# twin does the same).
                var unit = run.charCodeAt(cut - 1);
                if (cut > 1 && unit >= 0xD800 && unit <= 0xDBFF) cut--;
                while (cut > 1 && (run.charAt(cut - 1) === '~' || run.charAt(cut - 1) === '\\')) cut--;
                out += run.slice(0, cut) + '\n';
                run = run.slice(cut);
            }
            out += run;
            run = '';
        }
        for (var i = 0; i < line.length; i++) {
            var c = line.charAt(i);
            if (c === ' ' || c === '\t') { flushRun(); out += c; }
            else run += c;
        }
        flushRun();
        var pieces = out.split('\n');
        for (var p = 1; p < pieces.length; p++) pieces[p] = escapeContinuationStart(pieces[p]);
        return pieces.join('\n');
    }

    // Escapes emitted YAML lines for splicing into the render source.
    // Never wraps block-scalar content — an inserted newline there changes
    // the string's MEANING in YAML (unlike the JSON view, where wrap breaks
    // are only visual); the emitter already routes strings with overlong
    // runs to the quoted fallback, where a wrap is harmless again.
    function escapeYamlLinesForNote(yamlLines) {
        var out = [];
        for (var i = 0; i < yamlLines.length; i++) {
            var esc = escapeNoteLine(yamlLines[i].t);
            if (!yamlLines[i].block) esc = wrapNoteLongRuns(esc);
            var parts = esc.split('\n');
            for (var j = 0; j < parts.length; j++) out.push(parts[j]);
        }
        return out;
    }

    // Swaps each YAML-mode note's payload lines (gray header lines untouched)
    // for its cached escaped YAML lines in the original source — BEFORE
    // buildSourceWithNoteStates runs, so collapse/truncation and isLongNote
    // operate on the active format's line count.
    function applyNoteFormats(origSource, noteFormats, noteYamlLines) {
        if (!noteFormats || !noteYamlLines) return origSource;
        var any = false;
        for (var k in noteFormats) {
            if (noteFormats[k] === 'yaml' && noteYamlLines[k]) { any = true; break; }
        }
        if (!any) return origSource;
        var lines = origSource.split('\n');
        var out = [];
        var inNote = false;
        var nIdx = -1;
        var swapping = false;
        var headerDone = false;
        var afterGray = false;
        for (var i = 0; i < lines.length; i++) {
            var trimmed = lines[i].trim();
            if (!inNote && /^note(?:<<[^>]*>>)*\s+(left|right)/.test(trimmed)) {
                inNote = true;
                nIdx++;
                swapping = noteFormats[nIdx] === 'yaml' && !!noteYamlLines[nIdx];
                headerDone = false;
                afterGray = false;
                out.push(lines[i]);
                continue;
            }
            if (inNote && trimmed === 'end note') {
                if (swapping) {
                    var yl = noteYamlLines[nIdx];
                    for (var j = 0; j < yl.length; j++) out.push(yl[j]);
                }
                inNote = false;
                swapping = false;
                out.push(lines[i]);
                continue;
            }
            if (inNote && swapping) {
                if (!headerDone && isNoteMetaLine(trimmed)) { afterGray = true; out.push(lines[i]); continue; }
                if (!headerDone && afterGray && trimmed === '') { out.push(lines[i]); continue; }
                headerDone = true;
                continue; // payload line dropped — YAML lines are emitted before 'end note'
            }
            out.push(lines[i]);
        }
        return out.join('\n');
    }

    // The note's content lines in its ACTIVE display format — the line count
    // truncation and isLongNote must see (a SQL query unfolding to 30 YAML
    // lines is a long note in YAML view).
    function activeNoteContentLines(owner, noteIdx, rawContentLines) {
        if (!owner._noteFormats || owner._noteFormats[noteIdx] !== 'yaml') return rawContentLines;
        var yamlLines = owner._noteYamlLines && owner._noteYamlLines[noteIdx];
        if (!yamlLines) return rawContentLines;
        var header = [];
        var afterGray = false;
        for (var i = 0; i < rawContentLines.length; i++) {
            var trimmed = rawContentLines[i].trim();
            if (isNoteMetaLine(trimmed)) { afterGray = true; header.push(rawContentLines[i]); continue; }
            if (afterGray && trimmed === '') { header.push(rawContentLines[i]); continue; }
            break;
        }
        return header.concat(yamlLines);
    }

    // ── Shared eager-eligibility helpers ─────────────────────────────────────
    // The hover closure computes eligibility lazily on first hover; the toolbar
    // dropdown and _preProcessSource need the same verdicts eagerly for every
    // note of a container. All three share these container-level caches
    // (_noteFormatEligible / _noteJsonText / _noteYamlLines, keyed by original
    // note index) so no note is ever reconstructed or emitted twice.

    function ensureNoteFormatEligible(owner, noteIdx, contentLines) {
        if (!owner._noteFormatEligible) owner._noteFormatEligible = {};
        var known = owner._noteFormatEligible[noteIdx];
        if (known === undefined) {
            var split = splitNoteCapFootnote(contentLines);
            var jsonText = reconstructNoteJson(split.lines);
            known = jsonText !== null;
            owner._noteFormatEligible[noteIdx] = known;
            if (known) {
                if (!owner._noteJsonText) owner._noteJsonText = {};
                owner._noteJsonText[noteIdx] = jsonText;
                if (split.footnote !== null) {
                    if (!owner._noteCapFootnote) owner._noteCapFootnote = {};
                    owner._noteCapFootnote[noteIdx] = split.footnote;
                }
            }
        }
        return known;
    }

    function ensureNoteYamlLines(owner, noteIdx) {
        if (!owner._noteYamlLines) owner._noteYamlLines = {};
        if (!owner._noteYamlLines[noteIdx]) {
            var jt = owner._noteJsonText && owner._noteJsonText[noteIdx];
            if (!jt) return false;
            var lines = escapeYamlLinesForNote(jsonTextToYamlLines(jt));
            // The row-cap footnote rides under the emitted YAML. It comes from
            // the note SOURCE, so it is already in the escaped form the source
            // wants and must not go through escapeYamlLinesForNote again.
            var footnote = owner._noteCapFootnote && owner._noteCapFootnote[noteIdx];
            if (footnote) lines = lines.concat([footnote]);
            owner._noteYamlLines[noteIdx] = lines;
        }
        return true;
    }

    // Flips every ELIGIBLE note of one container to the given format ('json'
    // or 'yaml'); ineligible notes are untouched. Returns whether any note's
    // format actually changed (so bulk callers can skip a no-op re-render).
    function setAllNoteFormats(container, format) {
        if (container.classList && container.classList.contains('puml-fragment')) return false;
        if (!container._noteOriginalSource) container._noteOriginalSource = container.getAttribute('data-plantuml');
        var source = container._noteOriginalSource;
        if (!source) return false;
        var noteBlocks = parseNoteBlocks(source);
        if (!container._noteFormats) container._noteFormats = {};
        var changed = false;
        for (var i = 0; i < noteBlocks.length; i++) {
            if (!ensureNoteFormatEligible(container, i, noteBlocks[i].contentLines)) continue;
            if (format === 'yaml' && !ensureNoteYamlLines(container, i)) continue;
            if ((container._noteFormats[i] || 'json') !== format) {
                container._noteFormats[i] = format;
                changed = true;
            }
        }
        return changed;
    }

    // ── Per-note appearance: full width ──────────────────────────────────────
    // It rides the only per-note width handle PlantUML has:
    // a `.className { … }` style block plus a stereotype on the note's header line.
    // Measured on the shipped engine AND on real Java PlantUML — the element selectors
    // (`note { … }`, `note<<x>> { … }`, `sequenceDiagram { note { … } }`) all silently ignore
    // MaximumWidth; only the class selector carries it. Nothing is emitted at generation time:
    // the class and the style block exist only in the client-side re-render source, exactly as
    // the YAML view's spliced lines do.
    var NOTE_WIDE_CLASS = 'kronNoteWide';
    // A note narrower than this is unreadable whatever the container says, and one wider than this
    // is past anything anyone asked for. The upper bound is a courtesy bound, not a correctness
    // requirement: PLANTUML_LIMIT_SIZE is raster-only (measured: the same source drew SVG at
    // 24185px uncropped and PNG at exactly 4096) and this engine runs at maxSvgSize 98304. Its job
    // is to stop a pathological container measurement, not to protect anything.
    var MIN_NOTE_WIDTH_PX = 320;
    var MAX_NOTE_WIDTH_PX = 4000;
    var FALLBACK_NOTE_WIDTH_PX = 1200;

    function noteWidthOf(container, idx) {
        return (container._noteWidths && container._noteWidths[idx]) || 'default';
    }

    function containerHasAppearance(container) {
        var k;
        if (container._noteWidths) for (k in container._noteWidths) if (container._noteWidths[k] === 'full') return true;
        return false;
    }

    // The style block, with its tags on their OWN lines: the fragment splitter recognises a style
    // block by its opening and closing tags standing alone on a line, and replicates it into every
    // fragment's prefix, so a one-line form would be dropped from every fragment but the first.
    function noteAppearanceStyle(widthPx) {
        var open = '<' + 'style>';
        var close = '</' + 'style>';
        return open + '\n .' + NOTE_WIDE_CLASS + ' {\n     MaximumWidth ' + widthPx + '\n }\n' + close;
    }

    // Stamps each note's appearance stereotypes onto its header line and injects the style block
    // once. Returns the source UNCHANGED when no note has a non-default appearance, which is every
    // report until someone clicks something.
    function applyNoteAppearance(source, container) {
        if (!containerHasAppearance(container)) return source;
        var widthPx = container._noteWidthPx || FALLBACK_NOTE_WIDTH_PX;
        var lines = source.split('\n');
        var out = [];
        var nIdx = -1;
        var injected = false;
        for (var i = 0; i < lines.length; i++) {
            var line = lines[i];
            var trimmed = line.trim();
            // Inject into the PREFIX region — before the first note, and next to the wrapWidth the
            // per-note MaximumWidth overrides for its own note.
            if (!injected && (trimmed.indexOf('skinparam wrapWidth') === 0 || trimmed === '@enduml')) {
                out.push(noteAppearanceStyle(widthPx));
                injected = true;
            }
            if (/^note(?:<<[^>]*>>)*\s+(left|right)/.test(trimmed)) {
                nIdx++;
                var stereotypes = '';
                if (noteWidthOf(container, nIdx) === 'full') stereotypes += '<<' + NOTE_WIDE_CLASS + '>>';
                if (stereotypes) {
                    // `note<<a>><<b>> left` and `note left <<a>><<b>>` both work; stamping at the
                    // keyword keeps the header's shape identical for every downstream matcher.
                    var lead = line.substring(0, line.length - line.trimStart().length);
                    out.push(lead + trimmed.replace(/^note/, 'note' + stereotypes));
                    continue;
                }
            }
            out.push(line);
        }
        if (!injected) out.unshift(noteAppearanceStyle(widthPx));
        return out.join('\n');
    }

    // The whole source-rebuild chain, in one place. Every caller — a per-note toggle, the zero-click
    // pre-process, and the bulk render queue — has to apply exactly the same passes in exactly the
    // same order, or the note indices they each compute stop agreeing with each other.
    // A container's own filter state, else its scenario's own choice, else the report's (one drawn without any state:
    // the pre-processor never saw it). Every reader resolves a missing flag this one way: the Databases toggle read it
    // as shown and every other reader as hidden, so changing such a diagram's notes hid its databases and steps
    // (4.26.8).
    function filterShown(container, flag) {
        return container[flag] === undefined ? scenarioChoice(container, flag) : !!container[flag];
    }

    // The state a diagram takes when it is drawn: its scenario's own choice where the scenario's toggle made one, else
    // the report's (5.0.0, plans/OPTION_C_PLAN.md F5). A diagram is given its source only when it is drawn, so a
    // scenario's toggle reaches the diagrams already drawn; until 5.0.0 one drawn after it took the report's state.
    function scenarioChoice(el, flag) {
        var scenario = el && el.closest ? el.closest('details.scenario') : null;
        return scenario && scenario[flag] !== undefined ? !!scenario[flag] : !!window[flag];
    }
    // Payloads ('expanded', 'truncated' or 'collapsed') the same way: the scenario's gear's choice, else the report's (B12).
    function scenarioDetails(el) {
        var scenario = el && el.closest ? el.closest('details.scenario') : null;
        return (scenario && scenario._detailsChoice) || window._detailsDefault;
    }

    // ── A long payload scrolls in its box (5.4.0, plans/LONG_NOTE_SCROLL_PLAN.md) ──────────────────────────────────
    // A payload whose body would draw more than window._payloadScrollLines lines (0: never) is drawn that many lines
    // tall, then its `...` line and one clear row as wide as its widest line, and a scroll box laid over its body rows
    // holds the whole body as text. Under `skinparam wrapWidth` the engine paints every word and every space of a note as
    // its own <text>, so a note of 1,500 lines was 11,000 elements and three diagrams; capped, it is one diagram.
    // The cap is a step of the composer's own, after the note states and before the filters, where every note still has
    // its index in the original source. What it records for each capped note belongs to the picture drawn from that
    // source: installNoteScroll gives it to the diagram as the picture is swapped in, never with a source composed since,
    // as the cap makes different note states draw the same source (Truncated at 100 lines and Expanded both draw 40).
    var NOTE_CLEAR_INK = '<color:#FFFFFF00>';
    // About 3 em of no-break spaces after the widest line: room for a classic scrollbar beside it.
    var NOTE_SCROLL_ROOM = '          ';
    // The generator's own emphasis around a line's content (PlantUml/JsonFocusFormatter.cs, FocusFields): a payload's
    // `<` is always escaped, so a tag in a note line is Kronikol's.
    var NOTE_EMPHASIS_OPEN = /^<(b|i|u|color:[^>]+|size:\d+)>/;

    // How many of a note's lines are its meta lines: the key line, the grey header lines and the blank lines after them.
    function noteMetaCount(contentLines) {
        var n = 0, afterMeta = false;
        for (; n < contentLines.length; n++) {
            var t = contentLines[n].trim();
            if (isNoteMetaLine(t)) { afterMeta = true; continue; }
            if (afterMeta && t === '') continue;
            break;
        }
        return n;
    }

    // A line's emphasis tags peeled off its content: { indent, tags, content }, the outermost tag first.
    function peelEmphasis(line) {
        var indent = /^\s*/.exec(line)[0];
        var rest = line.slice(indent.length);
        var tags = [];
        var m;
        while ((m = NOTE_EMPHASIS_OPEN.exec(rest))) {
            var close = '</' + m[1].replace(/:.*$/, '') + '>';
            if (rest.length < m[0].length + close.length || rest.slice(-close.length) !== close) break;
            tags.push(m[1]);
            rest = rest.slice(m[0].length, rest.length - close.length);
        }
        // a header line the body carries (a long URL's "[Full path]"): its grey runs to the line's end, unclosed
        var header = !tags.length && NOTE_HEADER_TAG.exec(rest);
        if (header) {
            tags.push(header[0].slice(1, -1));
            rest = rest.slice(header[0].length);
        }
        return { indent: indent, tags: tags, content: rest };
    }
    // A note line without that emphasis, for the note's copies (context-menu-script.js): the tags are Kronikol's markup,
    // not the payload, and "Copy box text" copied them as text until 5.4.0. A carriage return at the line's end stays.
    window._stripNoteEmphasis = function(line) {
        var cr = /\r$/.test(line) ? '\r' : '';
        var peeled = peelEmphasis(cr ? line.slice(0, -1) : line);
        return peeled.indent + withoutFontTags(peeled.content) + cr;
    };
    // A form body's grey `&` after each field (PlantUmlCreator.FormatFormFieldLines): Kronikol's markup, which the copies
    // and the box drop, keeping the `&` (5.4.0; the copies kept it as text before). A font tag of the payload's own has its
    // escape's `~` before it and is text: it went as the divider's does and left the `~` behind, and the box drew the rest
    // of its line in the tag's colour (#206).
    var NOTE_FONT_TAG = /(~?)<\/?font\b[^>]*>/g;
    var NOTE_FONT_TAIL = /^([\s\S]*?[^~]|)<font color="([^"]*)">([\s\S]*)$/;
    function withoutFontTags(line) {
        return line.replace(NOTE_FONT_TAG, function(tag, escaped) { return escaped ? tag : ''; });
    }

    var _measureCtx = null;
    // A line's painted width in the note's face: the widest line by characters is not the widest drawn (bold, a smaller
    // size, wide and narrow letters).
    function paintedWidth(text, tags, base) {
        if (_measureCtx === null) {
            var canvas = document.createElement('canvas');
            _measureCtx = (canvas.getContext && canvas.getContext('2d')) || false;
        }
        if (!_measureCtx) return text.length;
        var size = base || 13, bold = false;
        tags.forEach(function(t) {
            if (t === 'b') bold = true;
            var sz = /^size:(\d+)$/.exec(t);
            if (sz) size = +sz[1];
        });
        _measureCtx.font = (bold ? 'bold ' : '') + size + 'px system-ui, sans-serif';
        return _measureCtx.measureText(text).width;
    }

    function shownNoteLine(content, yaml) {
        return stripZeroWidth(yaml ? unescapeNoteDisplayLine(content) : decodeNoteEscapes(content));
    }

    // The row that keeps a capped note as wide as the whole note: its widest body line with its colour tags dropped, so
    // nothing in it paints, drawn in a clear ink, then room for a scrollbar. The engine sizes a note by the lines it is
    // given and paints no text in a clear ink (plans/LONG_NOTE_SCROLL_PLAN.md M5).
    // A source written with CRLF line ends keeps a carriage return at the end of each note line: in the middle of a line
    // it has the engine paint the whole line as written, its colour tag too, so it is taken off first.
    // A widest line wider than the note wraps at would wrap as the clear row too, and a row the engine wraps adds a band
    // of clear rows under the cut: it is cut at a space to what fits on one row, which is as wide as the wrapped note is
    // drawn. A line no wider than that, which the engine draws on one row, is kept whole with its spaces made no-break,
    // which the engine never wraps at (the tags left in a line, <b>, <size:N> and <U+...>, hold no space: colour and
    // font tags are taken off above), so its room cannot push its last word onto a row of its own. Until 5.4.1 such a
    // line was cut too whenever it came within its room of 95% of the wrap width, and the note drawn narrower than the
    // line wrapped it in the box. `wraps` says the box's text will wrap, which the note's Wide button goes by before its
    // box is made.
    function clearWidthRow(bodyLines, yaml, wrapPx, base) {
        var widest = '', widestPx = -1;
        for (var i = 0; i < bodyLines.length; i++) {
            // a form body's divider markup paints in its own ink: it never reaches the clear row
            var line = withoutFontTags(bodyLines[i].replace(/\r$/, ''));
            var peeled = peelEmphasis(line);
            var px = paintedWidth(peeled.indent + shownNoteLine(peeled.content, yaml), peeled.tags, base);
            if (px > widestPx) { widestPx = px; widest = line; }
        }
        var row = widest.replace(/<\/?color(?::[^>]*)?>/g, '');
        var wraps = widestPx > (wrapPx || Infinity);
        if (!wraps) {
            var indent = /^ */.exec(row)[0];
            row = indent + row.slice(indent.length).replace(/ /g, '\u00A0');
        } else {
            var fit = (wrapPx || Infinity) * 0.95 - paintedWidth(NOTE_SCROLL_ROOM, [], base);
            var spaces = [];
            for (var k = 1; k < row.length; k++) if (row.charAt(k) === ' ' && row.charAt(k - 1) !== ' ') spaces.push(k);
            var lo = 0, hi = spaces.length - 1, best = -1;
            while (lo <= hi) {
                var mid = (lo + hi) >> 1, part = peelEmphasis(row.slice(0, spaces[mid]));
                if (paintedWidth(part.indent + shownNoteLine(part.content, yaml), part.tags, base) <= fit) { best = mid; lo = mid + 1; }
                else hi = mid - 1;
            }
            // a first word wider than that is a row of its own: the engine never breaks a word
            if (best < 0 && spaces.length) best = 0;
            if (best >= 0) row = row.slice(0, spaces[best]);
        }
        return { row: NOTE_CLEAR_INK + row + NOTE_SCROLL_ROOM, wraps: wraps };
    }

    // A note's font size: its stereotype's, from the diagram's style (the generator draws a message's note at 11 px,
    // `.eventNote`), else the engine's 13.
    function noteFontSize(source, noteLine) {
        var stereotype = /<<([\w-]+)>>/.exec(noteLine || '');
        var style = stereotype && new RegExp('\\.' + stereotype[1] + '\\s*\\{[^}]*?\\bFontSize\\s+(\\d+)').exec(source);
        return style ? +style[1] : 13;
    }

    // A note line cut at a space to at most `max` characters, its emphasis kept round what is left; a line with no
    // space that early is cut at `max`, short of an escape the cut would split.
    function cutNoteLine(line, max) {
        var cr = /\r$/.test(line) ? '\r' : '';
        if (cr) line = line.slice(0, -1);
        if (line.length <= max) return line + cr;
        var p = peelEmphasis(line);
        var open = p.tags.map(function(t) { return '<' + t + '>'; }).join('');
        var close = p.tags.slice().reverse().map(function(t) { return '</' + t.replace(/:.*$/, '') + '>'; }).join('');
        var content = p.content.slice(0, Math.max(1, max - p.indent.length - open.length - close.length));
        var space = content.lastIndexOf(' ');
        content = space > 0 ? content.slice(0, space) : content.replace(/<U\+[0-9A-Fa-f]*$|~$/, '');
        return p.indent + open + content + close + cr;
    }

    // The width at which the engine wraps a note's lines: a widened note's own, else the diagram's wrapWidth.
    function noteWrapPx(container, wrapWidth, idx) {
        return noteWidthOf(container, idx) === 'full' ? (container._noteWidthPx || FALLBACK_NOTE_WIDTH_PX) : wrapWidth;
    }

    // Caps every payload of a composed source whose body is longer than `cap` lines. Returns the capped source and, for
    // each capped note, its record under the note's index in this source, which is its original index (the filters
    // come after): the body's lines as the note would have drawn them, whether they are the YAML view's, and how many
    // meta lines are drawn above them.
    function capLongNotes(container, source, cap) {
        if (!(cap > 0) || !source) return { source: source, records: null };
        var blocks = parseNoteBlocks(source);
        var lines = null, records = null;
        var wrapWidth = /^\s*skinparam\s+wrapWidth\s+(\d+)/m.exec(source);
        wrapWidth = wrapWidth ? +wrapWidth[1] : Infinity;
        for (var b = blocks.length - 1; b >= 0; b--) {
            var content = blocks[b].contentLines;
            var meta = noteMetaCount(content);
            var body = content.slice(meta);
            // a truncated note's cut is not a line of its payload: a Payload length at the cap or under it draws as it did
            var cut = noteStepState((container._noteSteps && container._noteSteps[b]) || 0) === 'truncated'
                && body.length && body[body.length - 1] === '...';
            if (body.length - (cut ? 1 : 0) <= cap) continue;
            if (!lines) { lines = source.split('\n'); records = {}; }
            var yaml = !!(container._noteFormats && container._noteFormats[b] === 'yaml');
            var width = clearWidthRow(body, yaml, noteWrapPx(container, wrapWidth, b), noteFontSize(source, lines[blocks[b].start]));
            var clear = width.row;
            records[b] = { lines: body, yaml: yaml, metaLines: meta, wraps: width.wraps };
            var drawn = content.slice(0, meta);
            // with nothing drawn above the body, a clear row the top-right buttons sit on
            if (!meta) drawn.push(NOTE_CLEAR_INK + '.');
            // fewer lines when long ones would carry the note past the characters at which the page cuts a note across
            // diagrams (plantuml-browser-render-script.js): it stays one note, with one box
            var room = (window._maxNoteChars || Infinity) - drawn.concat(['...', clear]).join('\n').length;
            var shown = 0;
            while (shown < cap && body[shown].length + 1 <= room) {
                room -= body[shown].length + 1;
                shown++;
            }
            // a first line alone past that limit is drawn cut at a space, so the note keeps one body row under its box
            drawn = drawn.concat(shown ? body.slice(0, shown) : [cutNoteLine(body[0], room - 1)], ['...', clear]);
            lines.splice.apply(lines, [blocks[b].start + 1, content.length].concat(drawn));
        }
        return lines ? { source: lines.join('\n'), records: records } : { source: source, records: null };
    }

    // Whether the cap would draw any of these notes shorter: a source with none is drawn as it is (_preProcessSource).
    function anyNoteCapped(noteBlocks) {
        var cap = window._payloadScrollLines;
        if (!(cap > 0)) return false;
        for (var i = 0; i < noteBlocks.length; i++) {
            var content = noteBlocks[i].contentLines;
            if (content.length - noteMetaCount(content) > cap) return true;
        }
        return false;
    }

    // A capped note's box lines, as "Copy box text" reads a note: the width budget's breaks joined, then the escapes
    // undone; the emphasis is peeled off each line and given back as elements, never as markup.
    function scrollBoxLines(record) {
        var lines = record.lines.map(function(l) { return l.replace(/\r$/, ''); });
        return rejoinWrappedNoteLines(liftEmphasisOverJoins(lines).join('\n')).split('\n').map(function(l) {
            var p = peelEmphasis(l);
            var divider = NOTE_FONT_TAIL.exec(p.content);
            return {
                indent: p.indent, tags: p.tags, text: shownNoteLine(divider ? divider[1] : p.content, record.yaml),
                tail: divider ? { color: divider[2], text: shownNoteLine(withoutFontTags(divider[3]), record.yaml) } : null
            };
        });
    }
    function fillScrollBox(box, lines) {
        var frag = document.createDocumentFragment();
        for (var i = 0; i < lines.length; i++) {
            var line = lines[i];
            if (line.indent) frag.appendChild(document.createTextNode(line.indent));
            if (line.tags.length) {
                var span = document.createElement('span');
                line.tags.forEach(function(t) {
                    if (t === 'b') span.style.fontWeight = 'bold';
                    else if (t === 'i') span.style.fontStyle = 'italic';
                    else if (t === 'u') span.style.textDecoration = 'underline';
                    else if (/^size:/.test(t)) span.style.fontSize = t.slice(5) + 'px';
                    else if (/^color:/.test(t)) span.style.color = t.slice(6);
                });
                span.textContent = line.text;
                frag.appendChild(span);
            } else if (line.text) {
                frag.appendChild(document.createTextNode(line.text));
            }
            if (line.tail) {
                var tail = document.createElement('span');
                tail.style.color = line.tail.color;
                tail.textContent = line.tail.text;
                frag.appendChild(tail);
            }
            if (i < lines.length - 1) frag.appendChild(document.createTextNode('\n'));
        }
        box.textContent = '';
        box.appendChild(frag);
    }

    // ── The box ──────────────────────────────────────────────────────────────────────────────────────────────────────
    // A <foreignObject> holding a scrolling <div>, laid over the note's body rows inside the SVG, so it keeps its place at
    // every zoom. It is made and filled only when its note comes within a window height of the window: a box costs the
    // layout of its text once, and 100 boxes of 1,500 lines made at once held the first paint for 0.3 to 0.5 s (M4).
    // Until then the note reads like a truncated one.
    var XHTMLNS = 'http://www.w3.org/1999/xhtml';
    var _scrollBoxWatch = null, _scrollBoxObserved = [];
    function watchScrollBox(anchor, make) {
        if (typeof IntersectionObserver === 'undefined') { make(); return; }
        anchor._noteScrollMake = make;
        if (_scrollBoxBlind) { pollScrollBox(anchor); return; }
        if (!_scrollBoxWatch) {
            _scrollBoxWatch = new IntersectionObserver(function(entries) {
                entries.forEach(function(e) {
                    var fn = e.target._noteScrollMake;
                    if (!e.isIntersecting) {
                        // read as a box with no height, though the note has one: this observer cannot see it come near
                        if (fn && !e.boundingClientRect.height && e.target.getBoundingClientRect().height) blindScrollBoxWatch();
                        return;
                    }
                    // a box that could not be made (nothing measured yet) is tried again when the note next comes near
                    if (fn && !fn()) return;
                    _scrollBoxWatch.unobserve(e.target);
                    e.target._noteScrollMake = null;
                });
            }, { rootMargin: '100% 0px' });
        }
        _scrollBoxObserved = _scrollBoxObserved.filter(function(a) { return a._noteScrollMake && a.isConnected; });
        _scrollBoxObserved.push(anchor);
        _scrollBoxWatch.observe(anchor);
    }

    // WebKit's observer reads an SVG element inside the report's scaled <svg> as a box with no height at the svg's
    // corner, so it never saw a note come near and made no box (5.4.0). Once it misreads a note, every note waiting for a
    // box is checked by its own box as the page scrolls, against the observer's margin: a window height either side.
    var _scrollBoxBlind = false, _scrollBoxPolled = [], _scrollBoxTick = 0, _scrollBoxPolling = false;
    function blindScrollBoxWatch() {
        if (_scrollBoxBlind) return;
        _scrollBoxBlind = true;
        _scrollBoxWatch.disconnect();
        var observed = _scrollBoxObserved;
        _scrollBoxObserved = [];
        observed.forEach(function(a) { if (a._noteScrollMake && a.isConnected) pollScrollBox(a); });
    }
    function pollScrollBox(anchor) {
        if (_scrollBoxPolled.indexOf(anchor) < 0) _scrollBoxPolled.push(anchor);
        if (!_scrollBoxPolling) {
            _scrollBoxPolling = true;
            // capture: a scroll inside the page as well as the page's own; a scenario opened lays notes out unscrolled
            document.addEventListener('scroll', pollScrollBoxes, { capture: true, passive: true });
            window.addEventListener('resize', pollScrollBoxes, { passive: true });
            document.addEventListener('toggle', pollScrollBoxes, true);
        }
        pollScrollBoxes();
    }
    function pollScrollBoxes() {
        if (_scrollBoxTick) return;
        _scrollBoxTick = requestAnimationFrame(function() {
            _scrollBoxTick = 0;
            var near = window.innerHeight;
            _scrollBoxPolled = _scrollBoxPolled.filter(function(anchor) {
                var fn = anchor._noteScrollMake;
                if (!fn || !anchor.isConnected) return false;
                var r = anchor.getBoundingClientRect();
                if (!r.height || r.bottom < -near || r.top > 2 * near) return true;
                // a box that could not be made is tried again on the next check
                if (!fn()) return true;
                anchor._noteScrollMake = null;
                return false;
            });
        });
    }
    function unwatchScrollBox(anchor) {
        if (!anchor || !anchor._noteScrollMake) return;
        anchor._noteScrollMake = null;
        if (_scrollBoxWatch) _scrollBoxWatch.unobserve(anchor);
    }

    function isClearInk(t) {
        return /^#[0-9a-f]{6}00$/.test((t.getAttribute('fill') || '').toLowerCase());
    }

    // The rows a capped note's box lies over: from its first body row to its `...` row, the last row it paints (the clear
    // row paints nothing). The body's first row comes after the rows the meta lines paint, found by their text, as the
    // engine wraps a header line longer than the note. Rows are the texts' distinct baselines.
    function scrollBoxRows(grp, metaLines) {
        var texts = grp.texts.filter(function(t) { return !isClearInk(t); });
        var metaChars = metaLines.map(function(l) {
            return decodeNoteEscapes(l.replace(NOTE_HEADER_TAG_INDENTED, '').replace(NOTE_KEY_LINE_INDENTED, '$1Key '));
        }).join('').replace(/[\s​]+/g, '').length;
        var seen = 0, first = null;
        for (var i = 0; i < texts.length && !first; i++) {
            var chars = (texts[i].textContent || '').replace(/[\s​]+/g, '').length;
            if (seen >= metaChars && chars) first = texts[i];
            seen += chars;
        }
        if (!first) return null;
        var rows = [], byY = {};
        texts.forEach(function(t) {
            var y = t.getAttribute('y');
            if (!byY[y]) { byY[y] = []; rows.push({ y: parseFloat(y), texts: byY[y] }); }
            byY[y].push(t);
        });
        rows.sort(function(a, b) { return a.y - b.y; });
        for (var r = 0; r < rows.length; r++) if (rows[r].texts.indexOf(first) >= 0) return rows.slice(r);
        return null;
    }

    // The box: left where the note's text starts, right 4 px inside its body, top at the first body row's top, bottom at
    // the `...` row's bottom. The rows it hides keep their geometry under visibility: hidden. A text that paints nothing
    // says nothing of where the text is: WebKit gives one a box at 0,0 (a line's carriage return, which the engine draws as
    // a text of its own where the source's lines end in CRLF), and until SEARCH_PLAN the box started at the picture's left.
    function inkBox(t) {
        try { var b = t.getBBox(); return b.width || b.height ? b : null; } catch (e) { return null; }
    }
    function scrollBoxPlace(grp, rows) {
        var top = Infinity, bottom = -Infinity, left = Infinity, right = -Infinity, area = -1;
        grp.texts.forEach(function(t) {
            if (isClearInk(t)) return;
            var b = inkBox(t);
            if (b) left = Math.min(left, b.x);
        });
        rows[0].texts.forEach(function(t) { var b = inkBox(t); if (b) top = Math.min(top, b.y); });
        rows[rows.length - 1].texts.forEach(function(t) { var b = inkBox(t); if (b) bottom = Math.max(bottom, b.y + b.height); });
        grp.paths.forEach(function(p) {
            try { var b = p.getBBox(); if (b.width * b.height > area) { area = b.width * b.height; right = b.x + b.width; } } catch (e) {}
        });
        if (!isFinite(top) || !isFinite(bottom) || !isFinite(left) || !isFinite(right)) return null;
        return { x: left, y: top, width: right - 4 - left, height: bottom - top };
    }

    // Makes a capped note's box and fills it; it starts where the reader left the note's box before (Q9).
    function makeScrollBox(owner, grp, record, originalIdx, metaLines) {
        var rows = scrollBoxRows(grp, metaLines);
        var place = rows && scrollBoxPlace(grp, rows);
        if (!place || place.width <= 0 || place.height <= 0) return null;
        var lines = scrollBoxLines(record);
        var frame = document.createElementNS(SVGNS, 'foreignObject');
        frame.setAttribute('class', 'note-scroll-frame');
        // the note it belongs to, by its index in the original source
        frame.setAttribute('data-note', originalIdx);
        frame.setAttribute('x', place.x);
        frame.setAttribute('y', place.y);
        frame.setAttribute('width', place.width);
        frame.setAttribute('height', place.height);
        var box = document.createElementNS(XHTMLNS, 'div');
        box.className = 'note-scroll';
        // a Tab stop (WebKit focuses a scroller only with one), named for what it holds
        box.setAttribute('tabindex', '0');
        // a group, so its name is read out: ARIA allows no name on an element with no role
        box.setAttribute('role', 'group');
        box.setAttribute('aria-label', 'Payload, ' + lines.length.toLocaleString('en-US') + ' lines');
        var sample = rows[0].texts[0];
        box.style.fontFamily = sample.getAttribute('font-family') || 'system-ui, sans-serif';
        box.style.fontSize = (sample.getAttribute('font-size') || '13') + 'px';
        if (rows.length > 1) box.style.lineHeight = (rows[1].y - rows[0].y) + 'px';
        fillScrollBox(box, lines);
        frame.appendChild(box);
        // before the body's first row: a selection from the headers down takes the box's text with it, wherever under
        // the box it ends (context-menu-script.js, selectedSvgText); the rows after it are hidden, so it paints the same
        var first = rows[0].texts.reduce(function(a, b) {
            return a.compareDocumentPosition(b) & Node.DOCUMENT_POSITION_PRECEDING ? b : a;
        });
        first.parentNode.insertBefore(frame, first);
        rows.forEach(function(row) { row.texts.forEach(function(t) { t.classList.add('note-scroll-under'); }); });
        var kept = owner._noteScrollTop || (owner._noteScrollTop = {});
        if (kept[originalIdx]) box.scrollTop = kept[originalIdx];
        box.addEventListener('scroll', function() { kept[originalIdx] = box.scrollTop; }, { passive: true });
        grp._noteScrollFrame = frame;
        followScale(frame);
        return frame;
    }

    // ── WebKit and a box in a scaled picture (SEARCH_PLAN B16) ──
    // WebKit paints a scrolling box in a <foreignObject> at the size and place of the picture's own units, whatever size the
    // picture is drawn at (a zoom, or a wide diagram shrunk to fit, which is the default), while it reports the box where
    // it should be: the box spilled out of its card over the rest of the diagram, and a check of its geometry passed. There
    // the box is drawn at the picture's scale and place by a CSS transform of its own, read from the picture's matrix, and
    // again whenever the picture changes size; the wheel scrolls it where it is painted. Measured in WebKit 26.4 on Windows;
    // Safari not checked. Chromium and Firefox paint the box where it is and are left alone.
    var BOX_SCALED_BY_HAND = typeof navigator !== 'undefined' && /AppleWebKit/.test(navigator.userAgent || '')
        && !/Chrome|Chromium|Edg\//.test(navigator.userAgent || '');
    var _boxScaleWatch = null;
    function placeBoxByHand(frame) {
        var box = frame.firstChild, m = frame.getCTM ? frame.getCTM() : null;
        if (!box || !box.style || !m) return;
        var x = parseFloat(frame.getAttribute('x')) || 0, y = parseFloat(frame.getAttribute('y')) || 0;
        var plain = Math.abs(m.a - 1) < 1e-4 && Math.abs(m.d - 1) < 1e-4 && Math.abs(m.e) < 1e-3 && Math.abs(m.f) < 1e-3 && !m.b && !m.c;
        box.style.transformOrigin = plain ? '' : '0 0';
        box.style.transform = plain ? '' : 'translate(' + (m.a * x + m.e - x) + 'px,' + (m.d * y + m.f - y) + 'px) scale(' + m.a + ',' + m.d + ')';
        box._kScaled = !plain;
    }
    function followScale(frame) {
        if (!BOX_SCALED_BY_HAND) return;
        placeBoxByHand(frame);
        var svg = frame.ownerSVGElement;
        if (!svg || svg._kBoxesFollow) return;
        svg._kBoxesFollow = true;
        if (typeof ResizeObserver !== 'undefined') {
            if (!_boxScaleWatch) _boxScaleWatch = new ResizeObserver(function(entries) {
                entries.forEach(function(e) { Array.prototype.forEach.call(e.target.querySelectorAll('.note-scroll-frame'), placeBoxByHand); });
            });
            _boxScaleWatch.observe(svg);
        }
    }

    // Whether a box's text wraps: its laid-out height against its lines (a capped note's clear rows count as source lines
    // and paint nothing, so the painted rows say nothing about it).
    function scrollBoxWraps(frame) {
        var box = frame && frame.firstChild;
        if (!box) return false;
        var lineHeight = parseFloat(box.style.lineHeight) || parseFloat(getComputedStyle(box).lineHeight) || 0;
        var lines = box.textContent.split('\n').length;
        return lineHeight > 0 && box.scrollHeight > lines * lineHeight + 2;
    }

    // The records of the boxes a picture was drawn with, given to the diagram as the picture is swapped in and before it
    // is decorated. A picture drawn from another source than the records' gets none.
    function installNoteScroll(container, scroll, source) {
        container._noteScrollDrawn = scroll && scroll.source === source ? scroll : null;
    }
    // the first drawing (plantuml-browser-render-script.js), from the source _preProcessSource composed
    // A first drawing keeps the records composed for it, which its picture is given when the drawing ends: read from
    // the slot then, they could be a later compose's (the queue's reset after 15 s composes the same diagram again).
    function firstDrawing(el, drawn) {
        el._noteScrollFirst = { scroll: el._noteScrollPending, source: drawn };
        return drawn;
    }
    window._installNoteScroll = function(owner) {
        var first = owner._noteScrollFirst;
        installNoteScroll(owner, first && first.scroll, first && first.source);
    };
    // For the context menu: a boxed note's lines as the composer had them (its "current" text reads them in place of the
    // rows drawn under the box), and the source the picture was composed from before the cap (its "current" source).
    window._noteScrollLines = function(owner, originalIdx) {
        var scroll = owner && owner._noteScrollDrawn;
        var record = scroll && scroll.records && scroll.records[originalIdx];
        return record ? record.lines.slice() : null;
    };
    // Only for a picture with a capped note drawn from `source`, the source the menu reads as it opens: anything else
    // (a source set on the diagram since) is read as it stands.
    window._noteUncappedSource = function(owner, source) {
        var scroll = owner && owner._noteScrollDrawn;
        if (!scroll || !scroll.records || scroll.source !== source) return null;
        for (var k in scroll.records) return scroll.uncapped;
        return null;
    };

    function composeNoteSource(container, origSource, noteBlocks) {
        var withFormats = applyNoteFormats(origSource, container._noteFormats, container._noteYamlLines);
        var withAppearance = applyNoteAppearance(withFormats, container);
        // A folded note previews the lines it shows: its YAML when it is shown as YAML, where until SEARCH_PLAN (B13) the
        // preview was cut from the JSON of the original source.
        var shownBlocks = withFormats === origSource ? noteBlocks : parseNoteBlocks(withFormats);
        var built = buildSourceWithNoteStates(withAppearance, container._noteSteps, shownBlocks,
            !!container._headersHidden, container._truncateLines);
        var capped = capLongNotes(container, built, window._payloadScrollLines);
        var drawn = applyFilters(capped.source, container);
        // what the cap recorded, with the source it goes with: every caller takes it at once, as the next compose (a
        // prefetch's) replaces it
        container._noteScrollPending = {
            source: drawn,
            uncapped: capped.records ? applyFilters(built, container) : drawn,
            records: capped.records
        };
        return drawn;
    }

    // ── Choosing the width ───────────────────────────────────────────────────
    // `.plantuml-browser svg { max-width: 100% }` scales a diagram wider than its container DOWN
    // rather than scrolling it, so "wider" is only a readability win while the result still fits:
    // past the container, wider text is smaller text. "Full width" therefore means fill the
    // container exactly, and the arithmetic works from the SLACK rather than from the note's x
    // offset — Kronikol draws a REQUEST payload (the SQL note that prompted all this) as
    // `note left`, which is anchored at x=0, and widening it pushes the participants right instead
    // of extending the canvas, so noteBBox.x is not stable across the change.
    function containerInnerWidth(container) {
        var inner = container.clientWidth;
        if (!inner) {
            // A collapsed <details> measures 0. Fall back to the report body and recompute on the
            // next toggle, rather than computing a nonsense target from zero.
            inner = (document.body && document.body.clientWidth) || 0;
        }
        var padLeft = 0;
        try { padLeft = parseFloat(getComputedStyle(container).paddingLeft) || 0; } catch (e) {}
        return Math.max(0, inner - padLeft);
    }

    function drawnSvgWidth(container) {
        if (window._getDiagramNaturalWidth) {
            var measured = window._getDiagramNaturalWidth(container);
            if (measured > 0) return measured;
        }
        var svg = container.querySelector('svg');
        return svg ? svg.getBoundingClientRect().width : 0;
    }

    // The width a diagram is drawn at: its widest part's, when it is drawn in parts. Its first part
    // alone, which drawnSvgWidth reads, can be narrower than the rest (5.2.4).
    function drawnDiagramWidth(owner) {
        var parts = owner.querySelectorAll(':scope > .puml-fragment');
        if (!parts.length) return drawnSvgWidth(owner);
        var widest = 0;
        for (var i = 0; i < parts.length; i++) widest = Math.max(widest, drawnSvgWidth(parts[i]));
        return widest;
    }

    function clampNoteWidth(px) {
        return Math.round(Math.max(MIN_NOTE_WIDTH_PX, Math.min(MAX_NOTE_WIDTH_PX, px)));
    }

    // The widest note currently drawn in this container. MaximumWidth is a MAXIMUM, so one class
    // per diagram set from the widest note's slack leaves every narrower note exactly where it was.
    function widestDrawnNoteWidth(container) {
        var widest = 0;
        var svgs = container.querySelectorAll('svg');
        for (var i = 0; i < svgs.length; i++) {
            var groups = findNoteGroups(svgs[i]);
            for (var g = 0; g < groups.length; g++) {
                var w = getNoteBBox(groups[g]).width;
                if (w > widest) widest = w;
            }
        }
        return widest;
    }

    function computeNoteWidthTarget(container, noteWidth) {
        var drawn = drawnDiagramWidth(container);
        var inner = containerInnerWidth(container);
        if (!noteWidth) noteWidth = widestDrawnNoteWidth(container);
        if (!noteWidth || !drawn || !inner) return clampNoteWidth(FALLBACK_NOTE_WIDTH_PX);
        // Give the note the diagram's slack (or take it back, when the diagram already overflows).
        return clampNoteWidth(noteWidth + (inner - drawn));
    }

    // Flips one note between default and full width. Structurally the same operation as an
    // expand/truncate or a JSON/YAML flip: set per-note state, rebuild the source, re-render.
    function setNoteWidth(container, noteIdx, mode, measuredNoteWidth) {
        if (!container._noteWidths) container._noteWidths = {};
        if (noteWidthOf(container, noteIdx) === mode) return null;
        var oldMode = container._noteWidths[noteIdx];
        var oldPx = container._noteWidthPx;
        if (mode === 'full') container._noteWidthPx = computeNoteWidthTarget(container, measuredNoteWidth);
        container._noteWidths[noteIdx] = mode;
        // One correction pass after the render: widening a left note also moves the arrow labels
        // over the shifted lifelines, so the relation is not exactly linear.
        container._refineNoteWidth = mode === 'full';
        return redrawNote(container, function() {
            container._noteWidths[noteIdx] = oldMode;
            container._noteWidthPx = oldPx;
            container._refineNoteWidth = false;
        });
    }

    // Flips every note of one container, for the scenario- and report-level dropdowns. Returns
    // whether anything actually changed, so a bulk no-op skips its re-render.
    function setAllNoteWidths(container, mode) {
        if (container.classList && container.classList.contains('puml-fragment')) return false;
        if (!container._noteOriginalSource) container._noteOriginalSource = container.getAttribute('data-plantuml');
        var source = container._noteOriginalSource;
        if (!source) return false;
        var noteBlocks = parseNoteBlocks(source);
        if (noteBlocks.length === 0) return false;
        if (!container._noteWidths) container._noteWidths = {};
        var changed = false;
        if (mode === 'full') {
            var target = computeNoteWidthTarget(container, 0);
            if (container._noteWidthPx !== target) { container._noteWidthPx = target; changed = changed || true; }
        }
        for (var i = 0; i < noteBlocks.length; i++) {
            if (noteWidthOf(container, i) === mode) continue;
            container._noteWidths[i] = mode;
            changed = true;
        }
        return changed;
    }

    function buildSourceWithNoteStates(origSource, noteSteps, noteBlocks, hideHeaders, truncateLines) {
        var limit = truncateLines || window._truncateLines;
        var lines = origSource.split('\n');
        var newLines = [];
        var nIdx = 0;
        var inNote = false;
        var noteMode = 'normal'; // 'normal', 'collapsed', 'truncated'
        var truncateLineCount = 0;
        var justSkippedGray = false;
        var keyLineAbove = false;
        var noteContentEmitted = false;

        for (var i = 0; i < lines.length; i++) {
            var trimmed = lines[i].trim();
            if (!inNote && /^note(?:<<[^>]*>>)*\s+(left|right)/.test(trimmed)) {
                inNote = true;
                justSkippedGray = false;
                keyLineAbove = false;
                noteContentEmitted = false;
                newLines.push(lines[i]);
                var step = noteSteps[nIdx] || 0;
                var state = noteStepState(step);
                if (state === 'collapsed') {
                    noteMode = 'collapsed';
                    var preview = getNotePreview(noteBlocks[nIdx].contentLines);
                    if (preview) { newLines.push(preview); noteContentEmitted = true; }
                } else if (state === 'truncated') {
                    noteMode = 'truncated';
                    truncateLineCount = 0;
                } else {
                    noteMode = 'normal';
                }
                nIdx++;
                continue;
            }
            if (inNote && trimmed === 'end note') {
                if (noteMode === 'truncated' && truncateLineCount > limit) {
                    newLines.push('...');
                    noteContentEmitted = true;
                }
                // Ensure note is never empty — PlantUML must render text so that
                // findNoteGroups detects it and index alignment is preserved
                if (!noteContentEmitted) {
                    newLines.push('\u00A0');
                }
                inNote = false;
                noteMode = 'normal';
                justSkippedGray = false;
                newLines.push(lines[i]);
                continue;
            }
            if (noteMode === 'collapsed') continue;
            if (noteMode === 'truncated') {
                if (hideHeaders && NOTE_HEADER_TAG.test(trimmed)) { justSkippedGray = true; continue; }
                if (justSkippedGray && trimmed === '' && !keyLineAbove) continue;
                justSkippedGray = false;
                keyLineAbove = NOTE_KEY_LINE.test(trimmed);
                truncateLineCount++;
                if (truncateLineCount <= limit) {
                    newLines.push(lines[i]);
                    noteContentEmitted = true;
                }
                continue;
            }
            if (inNote && hideHeaders && NOTE_HEADER_TAG.test(trimmed)) { justSkippedGray = true; continue; }
            if (justSkippedGray && trimmed === '' && !keyLineAbove) continue;
            justSkippedGray = false;
            keyLineAbove = inNote && NOTE_KEY_LINE.test(trimmed);
            newLines.push(lines[i]);
            if (inNote) noteContentEmitted = true;
        }
        return newLines.join('\n');
    }

    var _svgCache = {};

    // The source a diagram's picture was drawn from, kept with the picture (5.1.1). Drawing the same source again draws
    // the same picture, so a toggle passes over a diagram it leaves as it was: an activity diagram under every filter,
    // a sequence diagram with no database calls under Databases. The picture is kept as well, so one replaced since by
    // anything else (an engine failure, a message, a note's own redraw) is drawn again.
    // The source before the cap is kept too (5.4.0): two note states can draw the same capped source while their boxes
    // hold different text, so a picture drawn from the same source with other records is decorated again, not passed over.
    function recordDrawn(container, source, scroll) {
        if (scroll === undefined) scroll = container._noteScrollPending;
        container._drawnSource = source;
        container._drawnSvg = container.querySelector('svg');
        container._drawnButtons = buttonsStateOf(container);
        container._drawnUncapped = scroll && scroll.source === source ? scroll.uncapped : source;
    }
    // What a note's buttons follow that its drawn source may not carry: a folded note shows its preview whatever the
    // headers, its format and the line limit, and its buttons (whether a + opens it, its tooltip, what a + opens to)
    // follow all three (5.2.5). And its step: a note's own buttons draw through the queue too (SEARCH_PLAN), and a note
    // cut at the line limit and drawn whole can draw one source.
    function buttonsStateOf(container) {
        var hh = container._headersHidden !== undefined ? container._headersHidden : window._headersHidden;
        return (hh ? 'h' : 's') + '|' + container._truncateLines + '|' + JSON.stringify(container._noteFormats || {})
            + '|' + JSON.stringify(container._noteSteps || {});
    }
    function pictureFrom(container, source) {
        return container._drawnSource === source && !!container._drawnSvg && container.querySelector('svg') === container._drawnSvg;
    }
    function drawnFrom(container, source, scroll) {
        return pictureFrom(container, source)
            && container._drawnUncapped === (scroll && scroll.source === source ? scroll.uncapped : source);
    }
    // for a diagram's first drawing (plantuml-browser-render-script.js), with the records composed for it (firstDrawing):
    // read from the slot when the drawing ends, they could be a later compose's
    window._recordDrawnSource = function(el, source) {
        var first = el._noteScrollFirst;
        recordDrawn(el, source, first ? first.scroll : null);
    };

    // A note's step (0 folded, 1 cut at the line limit, 2 whole), set and drawn: its buttons' way, and openNote's. Returns
    // the redraw's promise (kept with false when the drawing failed and the step went back), or null when the note was so.
    function setNoteState(container, noteIdx, targetStep) {
        if (!container._noteSteps) container._noteSteps = {};
        if (container._noteSteps[noteIdx] === targetStep) return null;
        var oldStep = container._noteSteps[noteIdx];
        container._noteSteps[noteIdx] = targetStep;
        return redrawNote(container, function() { container._noteSteps[noteIdx] = oldStep; });
    }

    // Flips a note between its JSON and YAML display format. Structurally the
    // same operation as an expand/truncate: flip per-note state → rebuild
    // source → re-render through the shared helper.
    function setNoteFormat(container, noteIdx, format) {
        if (!container._noteFormats) container._noteFormats = {};
        if ((container._noteFormats[noteIdx] || 'json') === format) return null;
        var oldFormat = container._noteFormats[noteIdx];
        container._noteFormats[noteIdx] = format;
        return redrawNote(container, function() { container._noteFormats[noteIdx] = oldFormat; });
    }

    // A note's state, changed at once where anything reads it, is drawn by the render queue once the task that changed it
    // is done, with whatever else the task changed (redrawLater): the queue waits for a drawing in flight, where until
    // SEARCH_PLAN a note's own redraw did nothing while any diagram drew, which one often is while the page scrolls, and a
    // press of a note's button was lost. `restore` gives the state back if the drawing fails, as the picture before stays.
    function redrawNote(container, restore) {
        return redrawLater([{ container: container }], null, restore).then(function(batch) {
            return !batch.failed(container);
        });
    }

    // A diagram drawn again in parts keeps its zoom, its level, its direction, its place across and its selection, on its
    // container, as a diagram drawn whole does (5.7.0, plans/ZOOM_EVERY_DIAGRAM_PLAN.md Z8): zoomBefore reads it while the
    // old picture is still on the page (a box taken off it reads no scroll), and zoomAfter gives it back once the new
    // parts are in, before their hooks, which apply it in its own direction. From 5.2.2 each new part took the zoom of
    // the part in its place.
    function zoomBefore(container) {
        return window._zoomState ? window._zoomState.of(container) : null;
    }

    function zoomAfter(container, zoom) {
        if (zoom) window._zoomState.give(container, zoom);
    }

    // A diagram's picture written again in its box: the box keeps its zoom, the level and the place across the picture
    // read before the swap, which takes the picture's zoomed width and the box's scroll with it (5.2.3).
    function swapPicture(container, html) {
        checkReadingPlace();
        var before = window._zoomState ? window._zoomState.of(container) : null;
        container.innerHTML = html;
        if (before) window._zoomState.give(container, before);
    }

    // A failed redraw keeps the picture drawn before, and the picture keeps its source: decorated again against the source
    // that failed, its box took its header rows from that source, and the menu's current source items read it (5.4.0).
    function keepDrawnSource(container, source) {
        if (source === null) container.removeAttribute('data-plantuml');
        else container.setAttribute('data-plantuml', source);
    }

    // A drawing the engine refused or never answered: the picture before stays with its source, and a note's state given
    // to it goes back to what that picture shows, its buttons with it (a note's redraw did so before it went through the
    // queue).
    function drawingFailed(item, drawnBefore) {
        item.failed = true;
        keepDrawnSource(item.container, drawnBefore);
        if (!item.restore || !item.restore.length) return;
        for (var r = item.restore.length - 1; r >= 0; r--) item.restore[r]();
        makeNotesCollapsible(item.container);
        addAssertionTooltips(item.container);
    }

    window._makeNotesCollapsible = makeNotesCollapsible;
    window._findNoteGroups = findNoteGroups;
    // The indices makeNotesCollapsible gave a drawn note ({ original, drawn }), or null for a note it did not reach.
    window._noteIndicesOf = function(grp) {
        var p = grp && grp.paths && grp.paths[0];
        return (p && p._noteIndices) || null;
    };
    window._getNoteBBox = getNoteBBox;
    window._paintedNoteRowCount = paintedRowCount;
    window._applyNoteAppearance = applyNoteAppearance;
    window._parseNoteBlocks = parseNoteBlocks;
    window._getNotePreview = getNotePreview;
    window._rejoinWrappedNoteLines = rejoinWrappedNoteLines;
    window._liftEmphasisOverJoins = liftEmphasisOverJoins;
    window._stripZeroWidth = stripZeroWidth;
    window._computeGlobalNoteIndex = computeGlobalNoteIndex;
    // Pure JSON ⇄ YAML functions, exposed for the Playwright unit-style fixture
    window._noteFormatInternals = {
        reconstructNoteJson: reconstructNoteJson,
        splitNoteCapFootnote: splitNoteCapFootnote,
        jsonTextToYamlLines: jsonTextToYamlLines,
        escapeYamlLinesForNote: escapeYamlLinesForNote,
        applyNoteFormats: applyNoteFormats,
        escapeNoteLine: escapeNoteLine,
        unescapeNoteDisplayLine: unescapeNoteDisplayLine
    };
    // The copy-text path in context-menu-script.js recovers displayed YAML
    // lines from their escaped splice form through this.
    window._noteUnescapeDisplayLine = unescapeNoteDisplayLine;

    // Global defaults — the __…__ tokens are substituted at generation time from the report's
    // resolved toggle defaults (GetCollapsibleNotesScript), so each HTML file seeds its own
    // configured start states; the values below drive the zero-click render pipeline.
    window._headersHidden = __HEADERS_HIDDEN_DEFAULT__;
    window._truncateLinesDefault = __TRUNCATE_LINES_DEFAULT__;
    window._truncateLines = window._truncateLinesDefault;
    window._detailsDefault = '__DETAILS_DEFAULT__';
    window._assertionsVisible = __ASSERTIONS_VISIBLE_DEFAULT__;
    window._stepsVisible = __STEPS_VISIBLE_DEFAULT__;
    window._databasesVisible = __DATABASES_VISIBLE_DEFAULT__;
    window._eventsVisible = __EVENTS_VISIBLE_DEFAULT__;
    window._setupVisible = __SETUP_VISIBLE_DEFAULT__;
    window._noteFormatDefault = '__NOTE_FORMAT_DEFAULT__';
    window._noteWidthDefault = '__NOTE_WIDTH_DEFAULT__';
    // The most body lines a payload draws before it scrolls in its box (PayloadScrollLines, 5.4.0); 0 never caps.
    window._payloadScrollLines = __PAYLOAD_SCROLL_LINES_DEFAULT__;

    // The note ends at a line reading `end note`: its message can say "the end notes" mid-line, which ended the match
    // there and left the rest of the note in the source, so hiding assertions broke the diagram (§12.6). A message line
    // reading exactly `end note` is written as code points (EscapePreprocessorLine), so the first such line is the end.
    // A marker goes with its own lines and the one line break after them, so the statements around it stay on lines
    // of their own (the m flag lets a marker that follows another start where that one ended). Taking the break on
    // both sides once ran the statement before a marker into the one after it wherever lines end in LF.
    function stripAssertionNotes(source) {
        return source.replace(/^[ \t]*hnote across <<assertionNote>>[^\n]*\n(?:[^\n]*\n)*?[ \t]*end note\r?(?:\n|$)/gm, '');
    }

    function stripStepDelimiters(source) {
        return source.replace(/^[ \t]*hnote across <<stepDelimiter>>[^\n]*(?:\n|$)/gm, '');
    }

    function applyAssertionFilter(source, showing) {
        return showing ? source : stripAssertionNotes(source);
    }

    function applyStepsFilter(source, showing) {
        return showing ? source : stripStepDelimiters(source);
    }

    // The embedded component diagram (the architecture overview panel above the scenario
    // list) declares its dependency nodes with the same `database`/`collections` keywords
    // the databases filter strips from scenario sequence diagrams — but it is NOT a
    // scenario execution diagram: none of the filter toggles (details/headers/assertions/
    // steps/databases/note format) may rewrite or re-render it. An unguarded databases
    // filter silently drops dependency nodes and edges from the overview.
    function isComponentDiagramContainer(el) {
        return !!(el.closest && el.closest('.component-diagram-section'));
    }

    // The databases filter: the calls to and from the participants declared database or collections.
    function stripDatabaseCalls(source) {
        return stripParticipantCalls(source, 'database|collections');
    }

    // The events filter (5.0.0, D38): the calls to and from message brokers, the participants declared queue (Kafka,
    // Event Hubs, Pub/Sub, Service Bus), cut as the databases filter cuts a database's.
    function stripEventCalls(source) {
        return stripParticipantCalls(source, 'queue');
    }

    // The calls to and from the participants declared as one of `kinds` (a regex alternation), with their
    // declarations, the notes that follow a removed call or name such a participant, and its activations. A note's lines
    // are never statements (E9, 5.9.1): a line of a kept note reading like such a participant's call, its activation or
    // its declaration was taken out of the note, which the Setup filter stopped doing in 5.2.7.
    function stripParticipantCalls(source, kinds) {
        var S = window._diagramStatements;
        var opensNote = S ? S.opensNote : function () { return false; };
        var closesNote = S ? S.closesNote : function (t) { return /^end\s*[hr]?note$/i.test(t); };
        var lines = source.split('\n');
        // Find all the aliases of participants of those kinds, declared outside notes
        var aliases = [];
        var declRe = new RegExp('^(?:' + kinds + ')\\s+"[^"]*"\\s+as\\s+(\\S+)');
        var m, inBody = false;
        for (var d = 0; d < lines.length; d++) {
            var dt = lines[d].trim();
            if (inBody) { if (closesNote(dt)) inBody = false; continue; }
            if (opensNote(dt)) { inBody = true; continue; }
            if ((m = declRe.exec(dt)) !== null) aliases.push(m[1].replace(/\s.*$/, ''));
        }
        if (aliases.length === 0) return source;

        // Build set of escaped aliases for regex matching
        var escaped = aliases.map(function(a) { return a.replace(/[.*+?^${}()|[\]\\]/g, '\\$&'); });

        function isCall(line) {
            for (var i = 0; i < escaped.length; i++) {
                // Arrow where alias is the source
                if (new RegExp('^' + escaped[i] + '\\s+-').test(line)) return true;
                // Arrow where alias is the target
                if (new RegExp('^\\S+\\s+-[^\\n]*>\\s*' + escaped[i] + '(\\s|:|$)').test(line)) return true;
            }
            return false;
        }

        function isDecl(line) {
            return new RegExp('^(?:' + kinds + ')\\s+"[^"]*"\\s+as\\s+\\S+').test(line);
        }

        function isExplicitNote(line) {
            for (var i = 0; i < escaped.length; i++) {
                if (new RegExp('^note\\s+(?:left|right|over)\\s+(?:of\\s+)?' + escaped[i] + '(\\s|:|$)').test(line)) return true;
            }
            return false;
        }

        // Note start: "note left", "note right", "note<<stereotype>> left", etc.
        // but NOT "note left of alias" (handled separately above)
        function isPositionalNoteStart(line) {
            return /^note\s*(?:<<[^>]*>>)*\s+(?:left|right)\s*$/.test(line);
        }

        var result = [];
        var i = 0;
        var lastRemovedArrow = false;
        while (i < lines.length) {
            var line = lines[i];
            var trimmed = line.trim();

            if (isDecl(trimmed)) {
                // Skip the declaration
                i++;
                continue;
            }

            if (isCall(trimmed)) {
                // Skip the call and mark for trailing note removal
                lastRemovedArrow = true;
                i++;
                continue;
            }

            if (isExplicitNote(trimmed)) {
                // Skip a note block naming the alias
                if (trimmed.indexOf(':') !== -1) {
                    // Single-line note: "note left of alias: text"
                    i++;
                } else {
                    // Multi-line note: skip to its end (`end note`, `endnote`, `end hnote` ...)
                    i++;
                    while (i < lines.length && !closesNote(lines[i].trim())) i++;
                    if (i < lines.length) i++; // skip the note's end
                }
                continue;
            }

            // Remove positional notes that follow a removed call
            if (lastRemovedArrow && isPositionalNoteStart(trimmed)) {
                // Multi-line positional note following a removed arrow
                i++;
                while (i < lines.length && !closesNote(lines[i].trim())) i++;
                if (i < lines.length) i++; // skip the note's end
                continue;
            }

            // A note that stays keeps its lines as they are, through its end
            if (opensNote(trimmed)) {
                lastRemovedArrow = false;
                result.push(line);
                i++;
                while (i < lines.length && !closesNote(lines[i].trim())) result.push(lines[i++]);
                if (i < lines.length) result.push(lines[i++]);
                continue;
            }

            // Activate/deactivate for the alias
            var isActivate = false;
            for (var ai = 0; ai < escaped.length; ai++) {
                if (new RegExp('^(?:activate|deactivate)\\s+' + escaped[ai] + '\\s*$').test(trimmed)) {
                    isActivate = true;
                    break;
                }
            }
            if (isActivate) { i++; continue; }

            // Non-blank, non-removed line resets the trailing-note flag
            if (trimmed !== '') lastRemovedArrow = false;
            result.push(line);
            i++;
        }
        return result.join('\n');
    }

    function applyDatabasesFilter(source, showing) {
        return showing ? source : stripDatabaseCalls(source);
    }

    function applyEventsFilter(source, showing) {
        return showing ? source : stripEventCalls(source);
    }

    function applySetupFilter(source, showing) {
        return showing ? source : stripSetup(source);
    }

    // Every filter, in the one order every reader applies them, each with the diagram's state (filterShown): the setup
    // first, as it is found by the When step bar the steps filter takes out. A block the other four emptied goes with what
    // it held (5.9.1, REPORT_UI_FIXES_PLAN I3: a loop of database calls was drawn as an empty loop), and a source they
    // left as it was is returned as it came.
    function applyFilters(source, container) {
        var setup = applySetupFilter(source, filterShown(container, '_setupVisible'));
        var s = applyAssertionFilter(setup, filterShown(container, '_assertionsVisible'));
        s = applyStepsFilter(s, filterShown(container, '_stepsVisible'));
        s = applyDatabasesFilter(s, filterShown(container, '_databasesVisible'));
        s = applyEventsFilter(s, filterShown(container, '_eventsVisible'));
        return s === setup ? s : dropEmptiedBlocks(setup, s);
    }

    // The blocks of a diagram's lines, in the order they open, each with the lines that make it (its opener, its `else`
    // and `also` lines, its end) and whether it holds content: a message, a note of any kind, a `ref`, a divider, a delay,
    // a spacer, a `destroy` or a `return`, or a block that is kept; in a `box`, a declaration. A comment (an assertion's
    // location comment among them), an activation, `create`, `autonumber` and a blank line are none. A note's lines, a
    // multi-line ref's, a style block's and a block comment's are no statements. With `was`, the blocks of the source
    // before the filters: a block that holds nothing now and held something then is dropped, and a block whose only
    // content was a dropped block holds nothing. Null when the two are out of step.
    function readBlocks(lines, S, was) {
        var blocks = [], stack = [];
        var inNote = false, inRef = false, inStyle = false, inComment = false;
        var DECL = /^(?:participant|actor|boundary|control|entity|database|collections|queue)\b/i;
        var OTHER = /^(?:==|\.\.\.|\|\||destroy\b|return\b)/i;
        function top() { return stack[stack.length - 1]; }
        function holds() { if (stack.length) top().content = true; }
        function close(n) {
            var b = stack.pop();
            b.lines.push(n);
            b.closed = true;
            if (!was) b.held = b.content || b.kids.length > 0;
            else {
                var then = was.blocks[b.k];
                b.kept = b.content || b.kids.some(function (c) { return c.kept; }) || !then.closed || !then.held;
                b.dropped = !b.kept;
            }
            if (stack.length) top().kids.push(b);
        }
        for (var n = 0; n < lines.length; n++) {
            var t = lines[n].trim();
            if (inComment) { if (t.indexOf("'/") >= 0) inComment = false; continue; }
            if (inStyle) { if (/^<\/style>/i.test(t)) inStyle = false; continue; }
            if (inNote) { if (S.closesNote(t)) inNote = false; continue; }
            if (inRef) { if (/^end\s*ref$/i.test(t)) inRef = false; continue; }
            if (!t || t.charAt(0) === "'") continue;
            if (/^\/'/.test(t)) { inComment = t.indexOf("'/", 2) < 0; continue; }
            if (/^<style\s*>/i.test(t)) { inStyle = !/<\/style>/i.test(t); continue; }
            if (S.isMessage(t)) { holds(); continue; }
            if (S.isNote(t)) { holds(); inNote = S.opensNote(t); continue; }
            if (/^ref\b/i.test(t)) { holds(); inRef = t.indexOf(':') < 0; continue; }
            var box = /^box\b/i.test(t);
            if (box || S.opensBlock(t)) {
                var b = { k: blocks.length, opener: t, box: box, lines: [n], content: false, kids: [], closed: false };
                if (was && (b.k >= was.blocks.length || was.blocks[b.k].opener !== t)) return null;
                blocks.push(b);
                stack.push(b);
                continue;
            }
            if (/^end\s*box$/i.test(t)) { if (stack.length && top().box) close(n); continue; }
            if (/^(?:else|also)\b/i.test(t)) { if (stack.length && !top().box) top().lines.push(n); continue; }
            if (S.endsBlock(t)) { if (stack.length && !top().box) close(n); continue; }
            if (stack.length && top().box) { if (DECL.test(t)) holds(); continue; }
            if (OTHER.test(t)) holds();
        }
        if (was && blocks.length !== was.blocks.length) return null;
        return { blocks: blocks };
    }

    // The blocks the line filters emptied, taken out: `before` is the source they were given, `after` what they left.
    // They take statements out and never a block's opener or end, so the k-th block of `after` is the k-th of `before`. A
    // block goes when it holds nothing in `after` and held something in `before` (one written empty is the user's), with
    // its `else` and `also` lines and its end; the lines in it that are no content (an activation, a comment) stay where
    // they are. A block whose only content was a block that went goes too, which is how a Setup box holding only a loop of
    // database calls goes with the loop.
    function dropEmptiedBlocks(before, after) {
        var S = window._diagramStatements;
        if (!S) return after;
        var was = readBlocks(before.split('\n'), S, null);
        var lines = after.split('\n');
        var now = readBlocks(lines, S, was);
        if (!now) return after;
        var drop = {}, any = false;
        now.blocks.forEach(function (b) {
            if (!b.dropped) return;
            any = true;
            b.lines.forEach(function (n) { drop[n] = true; });
        });
        return any ? lines.filter(function (l, n) { return !drop[n]; }).join('\n') : after;
    }

    // The setup filter (5.0.0, D38): a scenario's setup, taken out of its sequence diagram's source. The setup is the
    // Setup frame where the report keeps setup apart (partition ... Setup ... end, the SeparateSetup option), and
    // otherwise everything before the first When step: the Given steps and the calls they made. The participants only
    // the setup used go with it. A source with neither, or whose cut would leave a frame or a loop open, comes back as
    // it was. Note bodies are never read as statements.
    function stripSetup(source) {
        if (!source) return source;
        // a block's opener and end read as the render script reads them, a message first (E5, 5.9.1): a call back from a
        // participant called Group read as an opener, so the Setup frame never closed and the setup was left in
        var S = window._diagramStatements;
        if (!S) return source;
        var lines = source.split('\n');
        var WHEN = /^hnote across <<stepDelimiter>>(?: #black:<color:white>|<<stepBody>>: )(?:<b>)?when\b/i;
        var CONTENT = /^(?:[A-Za-z0-9_]+\s*-|\[|note\b|hnote\b|rnote\b|==|\.\.\.|\|\|\||activate\b|deactivate\b|destroy\b|alt\b|opt\b|loop\b|par\b|break\b|critical\b|group\b|partition\b|end$|ref\b|delay\b)/;
        function noteStart(t) { return /^(?:note|hnote|rnote)\b/.test(t) && t.indexOf(':') < 0; }
        function noteEnd(t) { return /^end ?(?:note|hnote|rnote)$/.test(t) || t === 'endnote'; }
        // the statements outside note bodies and style blocks, with their line numbers
        var stmts = [], inNote = false, inStyle = false;
        for (var i = 0; i < lines.length; i++) {
            var t = lines[i].trim();
            if (inStyle) { if (/^<\/style>/.test(t)) inStyle = false; continue; }
            if (inNote) { if (noteEnd(t)) inNote = false; continue; }
            // (written without a literal style tag, which a report-wide scan could not tell from a real block); a block on
            // one line closes where it opens, where until 5.2.7 every statement after it was taken for its lines and the
            // setup stayed
            if (/^<style\s*>/.test(t)) { inStyle = !/<\/style>/.test(t); continue; }
            stmts.push({ i: i, t: t });
            if (noteStart(t)) inNote = true;
        }
        var drop = {}, cut = false, k, d;
        // the Setup frame, through the end that closes it
        for (k = 0; k < stmts.length; k++) {
            if (!/^partition\b.*\bSetup$/.test(stmts[k].t)) continue;
            d = 0;
            for (var j = k; j < stmts.length; j++) {
                if (S.opensBlock(stmts[j].t)) d++;
                else if (S.endsBlock(stmts[j].t)) d--;
                if (d === 0) break;
            }
            if (j >= stmts.length) return source;
            for (var n = stmts[k].i; n <= stmts[j].i; n++) drop[n] = true;
            cut = true;
            k = j;
        }
        if (!cut) {
            // everything from the first statement of the scenario to the first When step
            var first = -1, when = -1;
            for (k = 0; k < stmts.length; k++) {
                if (first < 0 && CONTENT.test(stmts[k].t)) first = k;
                if (WHEN.test(stmts[k].t)) { when = k; break; }
            }
            if (first < 0 || when <= first) return source;
            d = 0;
            for (k = first; k < when; k++) {
                if (S.opensBlock(stmts[k].t)) d++;
                else if (S.endsBlock(stmts[k].t)) { d--; if (d < 0) return source; }
            }
            if (d !== 0) return source;
            for (var m = stmts[first].i; m < stmts[when].i; m++) drop[m] = true;
        }
        var kept = lines.filter(function (l, x) { return !drop[x]; });
        // the participants nothing left calls, declared, go too, as long as one that is called stays
        var used = {}, anyCall = false, inN = false;
        kept.forEach(function (l) {
            var t = l.trim();
            if (inN) { if (noteEnd(t)) inN = false; return; }
            if (noteStart(t)) inN = true;
            var a = /^([A-Za-z0-9_]+)\s+-(?:\[[^\]]*\])?-?>+\s*([A-Za-z0-9_]+)/.exec(t);
            if (a) { used[a[1]] = used[a[2]] = true; anyCall = true; return; }
            var o = /^(?:h|r)?note\b.*?\b(?:over|of)\s+([A-Za-z0-9_]+)(?:\s*,\s*([A-Za-z0-9_]+))?/.exec(t);
            if (o) { used[o[1]] = true; if (o[2]) used[o[2]] = true; }
            var act = /^(?:activate|deactivate)\s+([A-Za-z0-9_]+)/.exec(t);
            if (act) used[act[1]] = true;
        });
        if (anyCall) {
            var DECL = /^(?:participant|actor|boundary|control|entity|database|collections|queue)\s+(?:"[^"]*"|\S+)(?:\s+as\s+([A-Za-z0-9_]+))?/;
            // a note's lines and a style block's are no declarations: until 5.2.7 "database connection opened" in a note
            // went as one, and so did a style block's participant { line
            var inBody = false, inCss = false;
            kept = kept.filter(function (l) {
                var t = l.trim();
                if (inCss) { if (/^<\/style>/.test(t)) inCss = false; return true; }
                if (inBody) { if (noteEnd(t)) inBody = false; return true; }
                if (/^<style\s*>/.test(t)) { inCss = !/<\/style>/.test(t); return true; }
                if (noteStart(t)) { inBody = true; return true; }
                var dm = DECL.exec(t);
                if (!dm) return true;
                var alias = dm[1] || (/^\S+\s+"?([^"\s]+)/.exec(l.trim()) || [])[1];
                return !alias || used[alias];
            });
        }
        return kept.join('\n');
    }

    // Parse assertion source locations from PlantUML comments
    function parseAssertionLocations(source) {
        if (!source) return [];
        var locs = [];
        var re = /^'__\^\*__:(.+)$/gm;
        var m;
        while ((m = re.exec(source)) !== null) {
            locs.push(m[1]);
        }
        return locs;
    }

    // Find assertion note groups in SVG by scanning for path+text groups
    // whose first text starts with ✓ or ✗. Unlike findNoteGroups(), this
    // does NOT filter by fold triangle — hnote across renders as a hexagonal
    // path without the fold corner that regular note left/right shapes have.
    // When a diagram has both regular notes and hnotes, findNoteGroups()
    // excludes hnotes because foldGroups is non-empty. Issue #53.
    // hnote across renders as polygon+text (not path+text like regular notes).
    function findAssertionNoteGroups(svg) {
        var mainG = null;
        for (var i = 0; i < svg.children.length; i++) {
            if (svg.children[i].tagName === 'g') { mainG = svg.children[i]; break; }
        }
        if (!mainG) return [];
        var children = Array.from(mainG.children);
        var groups = [];
        var ci = 0;
        while (ci < children.length) {
            if (children[ci].tagName === 'g') { ci++; continue; }
            var isShape = (children[ci].tagName === 'path' || children[ci].tagName === 'polygon')
                && hasNoteFill(children[ci]);
            if (isShape) {
                var grp = { paths: [], texts: [] };
                while (ci < children.length && (children[ci].tagName === 'path' || children[ci].tagName === 'polygon')) {
                    grp.paths.push(children[ci]);
                    ci++;
                }
                var noteBox = null;
                try {
                    var bb = grp.paths[0].getBBox();
                    noteBox = { x: bb.x, y: bb.y, right: bb.x + bb.width, bottom: bb.y + bb.height };
                } catch(e) {}
                while (ci < children.length) {
                    var tag = children[ci].tagName;
                    if (tag === 'text') { grp.texts.push(children[ci]); ci++; }
                    else if (noteBox && (tag === 'line' || tag === 'rect' || tag === 'circle')) {
                        try {
                            var ebb = children[ci].getBBox();
                            if (ebb.x >= noteBox.x - 2 && ebb.x + ebb.width <= noteBox.right + 2
                                && ebb.y >= noteBox.y - 2 && ebb.y + ebb.height <= noteBox.bottom + 2) {
                                ci++;
                            } else { break; }
                        } catch(e) { break; }
                    }
                    else { break; }
                }
                if (grp.paths.length > 0 && grp.texts.length > 0) {
                    var firstChar = (grp.texts[0].textContent || '').trim().charAt(0);
                    if (firstChar === '\u2713' || firstChar === '\u2717') {
                        groups.push(grp);
                    }
                }
            } else {
                ci++;
            }
        }
        return groups;
    }

    // The role pass on every picture under `el`, as it is shown (the render script's one helper, F1)
    function tagShown(el) {
        var roles = window._diagramRoles;
        if (roles && roles.tagShown) roles.tagShown(el);
    }

    // Add source-location tooltips to assertion note SVG groups. The locations are read from the source the picture was
    // drawn from, as a part's are (E14, 5.9.1): read from the source before the filters, a hidden setup's assertions
    // left their lines first, and every tooltip after them named an earlier assertion's line.
    function addAssertionTooltips(container) {
        var svg = container.querySelector('svg');
        if (!svg) return;
        var source = container.getAttribute('data-plantuml') || container._noteOriginalSource;
        if (!source) return;
        var locs = parseAssertionLocations(source);
        if (locs.length === 0) return;
        var groups = findAssertionNoteGroups(svg);
        var count = Math.min(locs.length, groups.length);
        for (var i = 0; i < count; i++) {
            var titleEl = document.createElementNS(SVGNS, 'title');
            titleEl.textContent = locs[i].replace(/:L/, ' L:');
            // Add tooltip to main path of the note
            var existing = groups[i].paths[0].querySelector('title');
            if (existing) existing.remove();
            groups[i].paths[0].appendChild(titleEl);
        }
    }
    window._addAssertionTooltips = addAssertionTooltips;

    // Pre-process source before initial render — applies current report-level defaults
    window._preProcessSource = function(el, source) {
        // what this drawing is composed with, for its picture when the drawing ends (firstDrawing)
        el._noteScrollFirst = null;
        // from here a note is opened by drawing the diagram again, no longer seeded for this drawing (openNote)
        el._kPreProcessed = true;
        var seed = el._noteSeed;
        el._noteSeed = null;
        // The component diagram renders its source untouched — filters never apply to it
        if (isComponentDiagramContainer(el)) return source;
        // The filters apply before note-block parsing, each with the state the diagram is drawn in
        el._assertionsVisible = scenarioChoice(el, '_assertionsVisible');
        el._stepsVisible = scenarioChoice(el, '_stepsVisible');
        el._databasesVisible = scenarioChoice(el, '_databasesVisible');
        el._eventsVisible = scenarioChoice(el, '_eventsVisible');
        el._setupVisible = scenarioChoice(el, '_setupVisible');
        var renderSource = applyFilters(source, el);
        // Always use the ORIGINAL source for note indexing so that
        // _noteSteps indices align with buildSourceWithNoteStates and
        // setNoteState, which both operate on the original source.
        var origNoteBlocks = parseNoteBlocks(source);
        if (origNoteBlocks.length === 0 && renderSource === source) return source;
        el._noteOriginalSource = source;
        if (origNoteBlocks.length === 0) return renderSource;
        // Payloads and Headers as the scenario's gear left them, else as the report's, as the filters above: until
        // SEARCH_PLAN (B12) a diagram drawn after the gear (another example row, one far down the page) took the report's
        var state = scenarioDetails(el);
        el._headersHidden = scenarioChoice(el, '_headersHidden');
        // Apply the note-format preference BEFORE the step loop, so isLongNote
        // counts the ACTIVE format's lines and the built source carries the
        // swapped YAML payloads — a container decompressed after a bulk YAML
        // command (el._noteFormatPreference, stamped by _setNoteFormat /
        // _setScenarioNoteFormat) or under a yaml report default renders
        // straight into YAML.
        var fmt = el._noteFormatPreference || window._noteFormatDefault;
        if (fmt === 'yaml') setAllNoteFormats(el, 'yaml');
        // Same contract for the width default. A container decompressed after a bulk command
        // (stamped by _setNoteWidth) or under a configured default renders straight into that
        // width rather than flashing the default first.
        var widthPref = el._noteWidthPreference || window._noteWidthDefault;
        if (widthPref === 'full' && setAllNoteWidths(el, 'full')) {
            // Nothing is drawn yet, so the target starts at the fallback and the correction pass
            // after the first render is what actually fits it to the container.
            el._refineNoteWidth = true;
        }
        // a note opened before its diagram was drawn (openNote): its format and width over the diagram's, before the
        // steps, which count the lines it shows
        if (seed && seedNoteLooks(el, seed, origNoteBlocks)) el._refineNoteWidth = true;
        var anyYaml = false;
        if (el._noteFormats) {
            for (var fk in el._noteFormats) {
                if (el._noteFormats[fk] === 'yaml') { anyYaml = true; break; }
            }
        }
        // Always initialize _noteSteps so that subsequent headers toggle
        // or details changes see the correct state (step 2 = expanded)
        if (!el._noteSteps) el._noteSteps = {};
        // Preserve per-element truncateLines if already set by a scenario-level change
        if (el._truncateLines === undefined) el._truncateLines = window._truncateLines;
        for (var i = 0; i < origNoteBlocks.length; i++) {
            var targetStep;
            var activeLines = activeNoteContentLines(el, i, origNoteBlocks[i].contentLines);
            if (state === 'expanded') { targetStep = 2; }
            else if (state === 'truncated') { targetStep = isLongNote(activeLines, el._truncateLines, el._headersHidden) ? 1 : 2; }
            else { targetStep = 0; }
            el._noteSteps[i] = targetStep;
        }
        // and its step, over the one the loop above gave every note, so the diagram is drawn once, already so
        if (seed) seedNoteSteps(el, seed, origNoteBlocks);
        if (state !== 'expanded' || el._headersHidden || anyYaml || seed) {
            return firstDrawing(el, composeNoteSource(el, source, origNoteBlocks));
        }
        if (containerHasAppearance(el)) return firstDrawing(el, composeNoteSource(el, source, origNoteBlocks));
        // a payload the cap draws shorter is composed too, so a report that starts Expanded caps its first drawing (5.4.0)
        if (anyNoteCapped(origNoteBlocks)) return firstDrawing(el, composeNoteSource(el, source, origNoteBlocks));
        el._noteScrollPending = null;
        return renderSource;
    };

    // ── What a redraw leaves until its diagram is near the screen (5.1.1) ──────────────────────────────
    // A report-level toggle, dropdown or Details command draws every diagram the page has drawn again. After each one
    // the page placed the note buttons, the notes' hover areas, the assertion tooltips and the zoom slider, each by
    // measuring the drawing. A diagram far from the screen sits in a feature or scenario the page does not lay out
    // (content-visibility: auto), and each measurement laid that one out, about 3 ms, so on a report with hundreds of
    // diagrams drawn a toggle held the page for seconds. None of these shows until the pointer is over the diagram.
    // A diagram far from the screen is still drawn again at once, so it never shows its old state and never changes
    // size as it is reached, and it gets them as it comes near. What shows without the pointer is done at once: the
    // card colours (the role pass runs on every picture added), a zoomed diagram's width, and the second pass that fits
    // a widened note to its diagram.
    //
    // Accessibility: the note buttons are for the mouse today. They are drawn in the SVG with no tabindex, role or key
    // handling, show on hover only, and the diagram's context menu opens on a right-click only. A diagram far from the
    // screen has no buttons until it comes near, so a keyboard route added later has to build them on the way in:
    //   - Give each diagram one Tab stop, its container (always in the page, drawn or not), with the arrow keys moving
    //     between its notes' buttons inside it (a roving tabindex) rather than a Tab stop per button. A focusin handler
    //     on the container calls decorateNow for a diagram still waiting, before the next key press; the browser
    //     scrolls a focused container into view, which brings it near in any case.
    //   - The buttons then need a role and an accessible name, Enter and Space to press them, and to show on
    //     :focus-within as they do on hover.
    //   - Or, simpler: open the diagram's context menu from the keyboard (the Menu key, or Shift+F10 on the focused
    //     container). Its note items copy and open a payload's text (context-menu-script.js); it would also need the
    //     note's own actions (expand, fold, format, width), its items focus and the arrow keys, and Escape already
    //     closes it. Keyboard zoom (Ctrl and + or -) acts on a diagram selected by a click; since 5.7.0 every drawn
    //     diagram's zoom slider is also reached by Tab, and its arrow keys zoom it.
    var NEAR_SCREENS = 0.5; // of the window's height, above and below it: about what the page lays out
    var REDRAW_SLICE_MS = 10;

    // How far a diagram is from the screen, in pixels (0 on it), reading nothing in a section the page does not lay
    // out: the feature's box first, then the scenario's, then the diagram's own, each only when the one around it is
    // near. Infinity for one that cannot show (a closed scenario, a hidden panel). `boxes` keeps one pass's readings.
    function screenDistance(el, boxes) {
        if (!el.isConnected || el.closest('details:not([open]), [hidden]')) return Infinity;
        var h = window.innerHeight, margin = h * NEAR_SCREENS;
        function away(node) {
            var d = boxes.get(node);
            if (d === undefined) {
                var r = node.getBoundingClientRect();
                d = !r.width && !r.height ? Infinity : r.bottom < 0 ? -r.bottom : r.top > h ? r.top - h : 0;
                boxes.set(node, d);
            }
            return d;
        }
        var feature = el.closest('.feature'), scenario = el.closest('.scenario');
        if (feature) { var df = away(feature); if (df > margin) return df; }
        if (scenario) { var ds = away(scenario); if (ds > margin) return ds; }
        return away(el);
    }

    // One observer for every diagram a queue holds or whose hover-only work waits: it says which are near the screen
    // (_kNear), and does the waiting work for one as it comes near.
    var nearWatch = window.IntersectionObserver ? new IntersectionObserver(function(entries) {
        entries.forEach(function(e) {
            e.target._kNear = e.isIntersecting;
            if (e.isIntersecting && e.target._kDecorate) decorateNow(e.target);
        });
    }, { rootMargin: (NEAR_SCREENS * 100) + '% 0px' }) : null;
    function watchNear(el) {
        if (nearWatch && !el._kWatched) { el._kWatched = true; nearWatch.observe(el); }
    }
    function unwatchNear(el) {
        if (nearWatch && el._kWatched && !el._kDecorate && !el._kQueued) {
            el._kWatched = false;
            el._kNear = undefined;
            nearWatch.unobserve(el);
        }
    }

    // A part drawn again from its engine text that the engine finds too large shows the part as written (Z12): the
    // render shim's own markup shows the text it was given, with the lines the page adds (the footbox line and the
    // lining-up row), until 5.7.3. Any other failure is the shim's to write: its message holds no source.
    function storedFailure(el, source) {
        return { onError: function(message) {
            if (!/too large/i.test(String(message == null ? '' : message)) || !window._tooLargeMarkup) return false;
            el.innerHTML = window._tooLargeMarkup(source);
            return true;
        } };
    }

    // The hover-only work after a drawing: the note buttons and hover areas, the assertion tooltips, the zoom slider. A
    // failure is reported and its caller goes on, as after a first drawing's hooks (5.5.3: a failure stopped the queue
    // that called it, and from 5.5.2 left the diagram counted as being drawn for good, its note buttons doing nothing).
    function decorateNow(el) {
        el._kDecorate = false;
        unwatchNear(el);
        if (!el.isConnected) return;
        try {
            makeNotesCollapsible(el);
            addAssertionTooltips(el);
            requestAnimationFrame(function() { if (window._addZoomButton) window._addZoomButton(el); });
        } catch (err) { console.error('Post-render hook error:', err); }
    }

    // The hover-only work for `el` now when it is near the screen, else as it comes near.
    function decorateWhenNear(el, near) {
        if (near || !nearWatch) { decorateNow(el); return; }
        el._kDecorate = true;
        watchNear(el);
    }

    // After a redraw of `el` (the diagram, or one of its fragments) for the diagram `owner`: the internal-flow links
    // and what shows at once, then the hover-only work once the picture is painted when it is near the screen, else as
    // it comes near.
    function afterRedraw(el, owner, near) {
        if (window._iflowBindLinks) window._iflowBindLinks(el, owner._noteOriginalSource);
        // The card colours now, inside the slice that drew the picture, so the slice's time counts them: the role pass
        // otherwise runs after the slice, on every picture it added. It runs before the notes' buttons are placed, as on
        // a diagram's first drawing.
        tagShown(el);
        if (owner._refineNoteWidth || !nearWatch) { decorateNow(el); return; }
        // the zoom is the diagram's, on its container, and given to every part at once: after the last part (5.7.0)
        var zoomBox = el === owner || !el.nextElementSibling || !el.nextElementSibling.classList.contains('puml-fragment') ? owner : null;
        if (zoomBox && (zoomBox.classList.contains('diagram-natural-size') || zoomBox.classList.contains('diagram-zoomed-out'))
            && window._restoreZoomState) window._restoreZoomState(zoomBox);
        el._kDecorate = true;
        watchNear(el);
        // near the screen, it gets them as soon as the page has painted its new picture, before the queue goes on; and
        // the diagram counts as being drawn until then, so what waits for its drawing to end (a note's button, another
        // control's queue, a test) finds its buttons in place (5.5.2: 5.5.1 ended the drawing with the picture)
        if (near) {
            el._kPaintOwner = owner;
            owner._kPaintWaits = (owner._kPaintWaits || 0) + 1;
            owner._noteRendering = true;
            paintWaiting.push(el);
        }
    }

    // A diagram near the screen drawn again by the queue shows its new picture first, and gets its hover-only work after
    // the paint (5.5.1): on a long diagram of many notes that work took longer than drawing it, and the page painted
    // nothing until it was done. Each waiting diagram is done in a task of its own, then the queue takes its next turn,
    // so no turn slips in before the paint either.
    var paintWaiting = [];
    function decorateAfterPaint(then) {
        afterPaint(function step() {
            var el = paintWaiting.shift();
            if (el) {
                if (el._kDecorate) decorateNow(el);
                // its diagram's drawing ends with the last of its parts' buttons
                var owner = el._kPaintOwner;
                el._kPaintOwner = null;
                if (owner && --owner._kPaintWaits <= 0) { owner._kPaintWaits = 0; owner._noteRendering = false; }
            }
            if (paintWaiting.length) setTimeout(step, 0);
            else then();
        });
    }

    // After the page's next paint: a frame's callback queues a task, which runs once that frame is painted. A page that
    // paints no frame (a background tab, a stalled renderer) goes on after PAINT_WAIT_MS all the same.
    var PAINT_WAIT_MS = 500;
    function afterPaint(fn) {
        var done = false;
        function run() { if (!done) { done = true; fn(); } }
        if (!document.hidden) requestAnimationFrame(function() { setTimeout(run, 0); });
        setTimeout(run, document.hidden ? 0 : PAINT_WAIT_MS);
    }

    // A pointer reaching a diagram whose hover-only work is still waiting (before the observer has said it is near)
    // gets it first, and so does a right-click: the context menu reads the note it was opened on from that work.
    ['mouseover', 'contextmenu'].forEach(function(type) {
        window.addEventListener(type, function(e) {
            var el = e.target && e.target.closest ? e.target.closest('.puml-fragment, .plantuml-browser') : null;
            if (el && el._kDecorate) decorateNow(el);
        }, true);
    });

    // Whether this task has redrawn for REDRAW_SLICE_MS already. A task's first call opens its slice, and a zero-delay
    // timer, which runs in a later task, closes it.
    var sliceOpen = false, sliceStart = 0;
    function redrawSliceSpent() {
        var now = performance.now();
        if (!sliceOpen) {
            sliceOpen = true;
            sliceStart = now;
            setTimeout(function() { sliceOpen = false; }, 0);
            return false;
        }
        return now - sliceStart > REDRAW_SLICE_MS;
    }

    // The reader's place a control took (context-menu-script.js, #227): let go before a picture is written when someone
    // else scrolled the window meanwhile, put back after every picture the queue writes, in the task that writes it, and
    // held while any queue runs.
    function checkReadingPlace() {
        if (window.kronikol_readingPlace) window.kronikol_readingPlace.check();
    }
    function keepReadingPlace() {
        if (window.kronikol_readingPlace) window.kronikol_readingPlace.keep();
    }

    // Shared serialized render queue — TeaVM engine uses shared global state
    function processRenderQueue(queue, onAllDone) {
        var renderWaitCount = 0, drawingWaitCount = 0;
        var place = window.kronikol_readingPlace;
        if (place) place.start();
        // Nearest the screen first (5.1.1), so what the reader is looking at shows the new state first however many
        // diagrams come after it. Every box is read before anything is written.
        var boxes = new Map();
        queue.forEach(function(item, i) {
            item.order = i;
            item.distance = screenDistance(item.container, boxes);
            item.container._kQueued = (item.container._kQueued || 0) + 1;
            watchNear(item.container);
        });
        queue.sort(function(a, b) { return (a.distance - b.distance) || (a.order - b.order); });
        var nearPx = window.innerHeight * NEAR_SCREENS;
        // the next diagram to draw: one the observer has seen come near the screen since, else the nearest
        function takeNext() {
            for (var i = 0; i < queue.length; i++) if (queue[i].container._kNear) return queue.splice(i, 1)[0];
            return queue.shift();
        }
        // whether a diagram is near the screen now: the observer's word once it has spoken, else this pass's reading
        function isNear(item) {
            var c = item.container;
            return c._kNear !== undefined ? c._kNear : item.distance <= nearPx;
        }
        function settled(item) {
            item.container._kQueued--;
            unwatchNear(item.container);
        }
        // The engine draws on several workers at once, and the queue waits for each drawing in turn, so a toggle that
        // changed every diagram took as long as all their drawings one after another. The next few diagrams' sources go
        // to the workers ahead of their turn (5.1.1), and their turn finds them drawn or drawing. It is called once the
        // diagram whose turn it is has gone to the engine, so that one is never queued behind them, and builds two
        // sources a call at most, so the turn it is called in stays short. Each source is built again at its turn, as
        // the state may have changed since.
        var ahead = 2 * Math.max(1, (window.plantuml && window.plantuml.maxParallel) || 1);
        function startAhead() {
            if (!window.plantuml || !window.plantuml.prefetch) return;
            var sources = [], built = 0;
            for (var i = 0; i < queue.length && i < ahead && built < 2; i++) {
                var next = queue[i], c = next.container;
                if (next.started || !c._noteOriginalSource) continue;
                next.started = true;
                built++;
                var src = composeNoteSource(c, c._noteOriginalSource, parseNoteBlocks(c._noteOriginalSource));
                if (pictureFrom(c, src) || _svgCache[src]) continue;
                var parts = window._splitWithChunkedNotes ? window._splitWithChunkedNotes(src) : [src];
                // a diagram in parts lined up is drawn from its row's engine texts, known once its outline is drawn (the
                // outline is kept, so its turn does not draw it again)
                var lined = parts.length > 1 && window._lineUpParts ? window._lineUpParts(parts) : null;
                if (lined) { lined.then(function(r) { window.plantuml.prefetch(r.engine); }); continue; }
                Array.prototype.push.apply(sources, parts.length > 1 ? (window._partEngineSources ? window._partEngineSources(parts) : parts) : [src]);
            }
            if (sources.length) window.plantuml.prefetch(sources);
        }
        function processNext() {
            // a diagram near the screen was just drawn again: its picture is painted and it is decorated first
            if (paintWaiting.length) { decorateAfterPaint(processNext); return; }
            if (queue.length === 0) {
                window._renderCompleteCount = (window._renderCompleteCount || 0) + 1;
                if (onAllDone) onAllDone();
                if (place) place.end();
                return;
            }
            // Wait for any in-flight initial render to complete before proceeding
            if (window._plantumlRendering) {
                renderWaitCount++;
                if (renderWaitCount > 300) {
                    // Stuck render — force-reset after 15s and proceed
                    window._plantumlRendering = false;
                } else {
                    setTimeout(processNext, 50);
                    return;
                }
            }
            renderWaitCount = 0;
            // A drawing put back from the cache costs no engine time, so a run of them was one task as long as all of them
            // together: seconds on a large report with every diagram drawn (5.1.1). The page gets a turn every
            // REDRAW_SLICE_MS, and a diagram that has come near the screen meanwhile goes next.
            if (redrawSliceSpent()) { setTimeout(processNext, 0); return; }
            var item = takeNext();
            var container = item.container;
            // A diagram being drawn again (by a note's button, or by another control's queue in parts, which swaps its
            // parts in a task each) waits for that drawing: passed over as drawn from this source by the parts still on
            // the page, or drawn alongside, it kept the earlier state (5.2.5).
            if (container._noteRendering && drawingWaitCount < 300) {
                drawingWaitCount++;
                queue.unshift(item);
                setTimeout(processNext, 50);
                return;
            }
            drawingWaitCount = 0;
            var origNoteBlocks = parseNoteBlocks(container._noteOriginalSource);
            var newSource = composeNoteSource(container, container._noteOriginalSource, origNoteBlocks);
            var scroll = container._noteScrollPending;
            // given back with the picture a failed drawing keeps (drawingFailed)
            var drawnBefore = container.getAttribute('data-plantuml');
            container.setAttribute('data-plantuml', newSource);
            // the picture on the page was drawn from this very source: drawing it again would draw it again
            if (drawnFrom(container, newSource, scroll)) {
                if (container._drawnButtons !== buttonsStateOf(container)) {
                    container._drawnButtons = buttonsStateOf(container);
                    var drawnParts = Array.from(container.querySelectorAll(':scope > .puml-fragment'));
                    (drawnParts.length ? drawnParts : [container]).forEach(function(el) { decorateWhenNear(el, isNear(item)); });
                }
                settled(item);
                processNext();
                return;
            }
            // The picture is right and only what the cap recorded differs (Payload length 100 and Expanded draw the same 40
            // lines of a long payload): its boxes and buttons are made again from the new records, with no engine call.
            if (pictureFrom(container, newSource)) {
                installNoteScroll(container, scroll, newSource);
                recordDrawn(container, newSource, scroll);
                var shownParts = container.querySelectorAll(':scope > .puml-fragment');
                var partsNear = isNear(item);
                if (shownParts.length) for (var sp = 0; sp < shownParts.length; sp++) afterRedraw(shownParts[sp], container, partsNear);
                else afterRedraw(container, container, partsNear);
                settled(item);
                processNext();
                return;
            }

            // Re-split into fragments if needed
            if (window._splitWithChunkedNotes) {
                var fragments = window._splitWithChunkedNotes(newSource);
                if (fragments.length > 1 || container.querySelector('.puml-fragment')) {
                    container._fragments = fragments;
                    // Preserve container height to prevent layout shift during re-render (one far from the screen is not
                    // read: the reading would lay its scenario out, and nobody sees it shift)
                    if (isNear(item)) container.style.minHeight = container.offsetHeight + 'px';
                    // Keep old children visible until new fragments are rendered
                    var oldChildren = Array.from(container.children);
                    container.dataset.rendered = '1';
                    // drawing until the swap, the cached parts a task each: a note's button and another queue wait for it
                    container._noteRendering = true;
                    var fragList = [];
                    for (var fi = 0; fi < fragments.length; fi++) {
                        var fragDiv = document.createElement('div');
                        fragDiv.className = 'puml-fragment puml-fragment-new';
                        fragDiv.id = container.id + '-frag-n-' + fi;
                        fragDiv.dataset.fragment = fi;
                        fragDiv.setAttribute('data-plantuml', fragments[fi]);
                        fragDiv.style.display = 'none';
                        container.appendChild(fragDiv);
                        fragList.push({ el: fragDiv, source: fragments[fi], engine: null });
                    }
                    // each part drawn from its engine text, its stored source as written, and lined up once the outline
                    // gives the row (5.7.0, plantuml-browser-render-script.js)
                    var partsLineUp = null;
                    function beginFragments(lined) {
                        partsLineUp = lined && lined.row ? lined : null;
                        var engine = lined ? lined.engine : window._partEngineSources ? window._partEngineSources(fragments) : fragments;
                        for (var ei = 0; ei < fragList.length; ei++) fragList[ei].engine = engine[ei];
                        // Render every new fragment in parallel on the workers; the loop below serves cache hits.
                        if (window.plantuml && window.plantuml.prefetch) window.plantuml.prefetch(fragList.map(function (f) { return f.engine; }));
                        startAhead();
                        renderNextFragment();
                    }
                    var fragI = 0;
                    function renderNextFragment() {
                        if (fragI >= fragList.length) {
                            var newEls = fragList.map(function(f) { return f.el; });
                            var fix = partsLineUp && window._lineUpCheck ? window._lineUpCheck(newEls, partsLineUp) : null;
                            if (fix) {
                                partsLineUp = fix;
                                for (var xi = 0; xi < fragList.length; xi++) { fragList[xi].engine = fix.engine[xi]; fragList[xi].el.innerHTML = ''; }
                                fragI = 0;
                                renderNextFragment();
                                return;
                            }
                            if (partsLineUp && window._lineUpPlace) window._lineUpPlace(newEls, partsLineUp);
                            container._lineUp = partsLineUp;
                            // All new fragments rendered — swap: remove old, show new
                            checkReadingPlace();
                            var zoom = zoomBefore(container);
                            for (var oi = 0; oi < oldChildren.length; oi++) {
                                if (oldChildren[oi].parentNode === container) container.removeChild(oldChildren[oi]);
                                // a fragment drawn before whose hover-only work was still waiting goes with it
                                oldChildren[oi]._kDecorate = false;
                                unwatchNear(oldChildren[oi]);
                            }
                            // drawn in parts now, the diagram has no buttons of its own to wait for: its parts get theirs
                            container._kDecorate = false;
                            container._noteRendering = false;
                            // sized and placed at the diagram's level while still hidden, so that the first frame shows
                            // them so and no part is laid out again after the paint (5.7.3, context-menu-script.js), at
                            // the width the zoom read before the old parts went (#227)
                            if (window._sizeHiddenParts) window._sizeHiddenParts(container, newEls, zoom);
                            var newFrags = container.querySelectorAll('.puml-fragment-new');
                            for (var ni = 0; ni < newFrags.length; ni++) {
                                newFrags[ni].style.display = '';
                                newFrags[ni].classList.remove('puml-fragment-new');
                                newFrags[ni].id = container.id + '-frag-' + ni;
                            }
                            zoomAfter(container, zoom);
                            installNoteScroll(container, scroll, newSource);
                            if (fragList.every(function(f) { return f.el.querySelector('svg'); })) recordDrawn(container, newSource, scroll);
                            // Apply post-render hooks after fragments are visible (getBBox needs visible elements)
                            var fragsNear = isNear(item);
                            for (var pi = 0; pi < fragList.length; pi++) afterRedraw(fragList[pi].el, container, fragsNear);
                            container.style.minHeight = '';
                            keepReadingPlace();
                            settled(item);
                            processNext();
                            return;
                        }
                        var fItem = fragList[fragI++];
                        // Yield between cached fragments: after the prefetch most fragments are synchronous cache
                        // hits (a toggle re-splits the diagram, and most come out as they were), and swapping them
                        // all in one task blocks the main thread for their sum (about half a second on a big diagram
                        // under load).
                        if (_svgCache[fItem.engine]) {
                            fItem.el.innerHTML = _svgCache[fItem.engine];
                            fItem.el.dataset.rendered = '1';
                            setTimeout(renderNextFragment, 0);
                            return;
                        }
                        // A fragment with nothing to draw (every arrow filtered away) is a message, not an
                        // engine call — plantuml.js answers an empty body with "Syntax Error?".
                        if (window._hasDrawableBody && !window._hasDrawableBody(fItem.source.split('\n'))) {
                            fItem.el.innerHTML = '<div class="no-interactions" data-nothing-to-draw="true">Nothing to draw with the current filters: this diagram holds only assertion notes or step bars. Turn on Assertions or Steps to see them.</div>';
                            fItem.el.dataset.rendered = '1';
                            renderNextFragment();
                            return;
                        }
                        window._plantumlRendering = true;
                        var fDone = false;
                        var fPoll = null;
                        function afterFrag() {
                            if (fDone) return;
                            fDone = true;
                            if (fPoll) clearInterval(fPoll);
                            // The engine may have written a failure instead of an <svg> ("Diagram too large
                            // for browser rendering…"): describe it, and never cache a failure as a result.
                            var failed = window._describeEngineFailure ? window._describeEngineFailure(fItem.el, fItem.source) : false;
                            if (!failed && fItem.el.querySelector('svg')) _svgCache[fItem.engine] = fItem.el.innerHTML;
                            else item.failed = true;
                            fItem.el.dataset.rendered = '1';
                            window._plantumlRendering = false;
                            // A shim cache hit completes synchronously — yield between fragments.
                            setTimeout(renderNextFragment, 0);
                        }
                        var fmo = new MutationObserver(function() {
                            // Any output — an <svg>, or the engine's text for a failure — completes the fragment.
                            // Waiting for an <svg> alone wedged the whole queue on a too-large fragment
                            // (window._plantumlRendering stuck true → every other render waits, then the
                            // 15 s force-reset let renders overlap in the engine's shared state).
                            if (!fItem.el.querySelector('svg') && !(fItem.el.textContent || '').trim()) return;
                            fmo.disconnect(); afterFrag();
                        });
                        fmo.observe(fItem.el, { childList: true, subtree: true });
                        var fPollCount = 0;
                        fPoll = setInterval(function() {
                            fPollCount++;
                            if (fDone) { clearInterval(fPoll); return; }
                            if (fItem.el.querySelector('svg') || (fItem.el.textContent || '').trim()) { clearInterval(fPoll); fmo.disconnect(); afterFrag(); return; }
                            if (fPollCount > 60) { // 15 s without any output: give this fragment up, keep the queue moving
                                clearInterval(fPoll); fmo.disconnect();
                                fItem.el.textContent = 'Render timed out for this fragment.';
                                afterFrag();
                            }
                        }, 250);
                        try { window.plantuml.render(fItem.engine.split('\n'), fItem.el.id, storedFailure(fItem.el, fItem.source)); } catch(e) { fmo.disconnect(); if (fPoll) clearInterval(fPoll); fItem.el.textContent = 'Render error: ' + ((e && e.message) ? e.message : String(e)); fItem.el.dataset.rendered = '1'; window._plantumlRendering = false; item.failed = true; renderNextFragment(); }
                    }
                    var linedParts = window._lineUpParts ? window._lineUpParts(fragments) : null;
                    if (linedParts) linedParts.then(beginFragments); else beginFragments(null);
                    return;
                }
            }

            // Single diagram — existing behavior
            // Check SVG cache first
            if (_svgCache[newSource]) {
                swapPicture(container, _svgCache[newSource]);
                installNoteScroll(container, scroll, newSource);
                recordDrawn(container, newSource, scroll);
                afterRedraw(container, container, isNear(item));
                keepReadingPlace();
                settled(item);
                processNext();
                return;
            }
            container._noteRendering = true;
            window._plantumlRendering = true;
            // Preserve container height to prevent layout shift during re-render (not read far from the screen, as above)
            if (isNear(item)) container.style.minHeight = container.offsetHeight + 'px';
            // Render into temporary child to keep old SVG visible until new one is ready
            // Use unique ID per render to prevent TeaVM global state leaking between sequential renders
            window._renderTmpCounter = (window._renderTmpCounter || 0) + 1;
            var renderTarget = document.createElement('div');
            renderTarget.id = container.id + '-render-tmp-' + window._renderTmpCounter;
            renderTarget.style.display = 'none';
            container.appendChild(renderTarget);
            var done = false;
            function afterRender() {
                if (done) return;
                done = true;
                var failed = window._describeEngineFailure ? window._describeEngineFailure(renderTarget, newSource) : false;
                var newSvg = renderTarget.innerHTML;
                swapPicture(container, newSvg);
                installNoteScroll(container, scroll, newSource);
                if (!failed && renderTarget.querySelector('svg')) { _svgCache[newSource] = newSvg; recordDrawn(container, newSource, scroll); }
                else item.failed = true;
                container._noteRendering = false;
                window._plantumlRendering = false;
                container.style.minHeight = '';
                afterRedraw(container, container, isNear(item));
                keepReadingPlace();
                settled(item);
                processNext();
            }
            var mo = new MutationObserver(function() {
                // An <svg>, or the engine's failure text (no <svg> for "Diagram too large…"), completes it.
                if (!renderTarget.querySelector('svg') && !(renderTarget.textContent || '').trim()) return;
                mo.disconnect();
                afterRender();
            });
            mo.observe(renderTarget, { childList: true, subtree: true });
            try { window.plantuml.render(newSource.split('\n'), renderTarget.id); startAhead(); } catch(e) { mo.disconnect(); if (renderTarget.parentNode) renderTarget.parentNode.removeChild(renderTarget); container._noteRendering = false; window._plantumlRendering = false; container.style.minHeight = ''; done = true; drawingFailed(item, drawnBefore); settled(item); processNext(); }
            var pollCount = 0;
            var poll = setInterval(function() {
                pollCount++;
                if (done) { clearInterval(poll); return; }
                var svg = renderTarget.querySelector('svg');
                if (svg && !svg.querySelector('.note-toggle-icon')) { clearInterval(poll); mo.disconnect(); afterRender(); }
                if (pollCount > 120) { clearInterval(poll); mo.disconnect(); if (renderTarget.parentNode) renderTarget.parentNode.removeChild(renderTarget); container._noteRendering = false; window._plantumlRendering = false; container.style.minHeight = ''; done = true; drawingFailed(item, drawnBefore); settled(item); processNext(); }
            }, 250);
        }
        processNext();
    }

    function buildDetailsQueue(containers, targetState, force) {
        var queue = [];
        containers.forEach(function(container) {
            if (container.classList.contains('puml-fragment')) return;
            if (isComponentDiagramContainer(container)) return;
            if (!container._noteOriginalSource) container._noteOriginalSource = container.getAttribute('data-plantuml');
            var noteBlocks = parseNoteBlocks(container._noteOriginalSource);
            if (noteBlocks.length === 0) return;
            if (!container._noteSteps) container._noteSteps = {};
            if (container._headersHidden === undefined) container._headersHidden = window._headersHidden;
            if (container._truncateLines === undefined) container._truncateLines = window._truncateLines;
            var containerLines = container._truncateLines;
            var hh = container._headersHidden !== undefined ? container._headersHidden : window._headersHidden;
            var needsUpdate = false;
            for (var i = 0; i < noteBlocks.length; i++) {
                var targetStep;
                if (targetState === 'expanded') {
                    targetStep = 2;
                } else if (targetState === 'truncated') {
                    // long by the lines the note shows: a YAML view can be longer than its JSON (5.2.4)
                    targetStep = isLongNote(activeNoteContentLines(container, i, noteBlocks[i].contentLines), containerLines, hh) ? 1 : 2;
                } else {
                    targetStep = 0;
                }
                if ((container._noteSteps[i] || 0) !== targetStep) {
                    container._noteSteps[i] = targetStep;
                    needsUpdate = true;
                }
            }
            if (needsUpdate || force) queue.push({ container: container, noteBlocks: noteBlocks });
        });
        return queue;
    }

    function buildHeadersQueue(containers, hiding) {
        var queue = [];
        containers.forEach(function(container) {
            if (container.classList.contains('puml-fragment')) return;
            if (isComponentDiagramContainer(container)) return;
            if (!container._noteOriginalSource) container._noteOriginalSource = container.getAttribute('data-plantuml');
            var noteBlocks = parseNoteBlocks(container._noteOriginalSource);
            if (noteBlocks.length === 0) return;
            if (container._truncateLines === undefined) container._truncateLines = window._truncateLines;
            if (!container._noteSteps) {
                container._noteSteps = {};
                var state = window._detailsDefault;
                var containerLines = container._truncateLines;
                for (var i = 0; i < noteBlocks.length; i++) {
                    if (state === 'expanded') { container._noteSteps[i] = 2; }
                    else if (state === 'truncated') { container._noteSteps[i] = isLongNote(activeNoteContentLines(container, i, noteBlocks[i].contentLines), containerLines, hiding) ? 1 : 2; }
                    else { container._noteSteps[i] = 0; }
                }
            }
            var wasHidden = !!container._headersHidden;
            if (wasHidden === hiding) return;
            container._headersHidden = hiding;
            // Adjust note steps: notes in truncated state (step 1) that are no longer
            // "long" under the new header visibility should auto-expand to step 2
            var containerLines = container._truncateLines;
            for (var i = 0; i < noteBlocks.length; i++) {
                var curStep = container._noteSteps[i] || 0;
                if (curStep === 1 && !isLongNote(activeNoteContentLines(container, i, noteBlocks[i].contentLines), containerLines, hiding)) {
                    container._noteSteps[i] = 2;
                }
            }
            queue.push({ container: container, noteBlocks: noteBlocks });
        });
        return queue;
    }

    // ── Pending state on the toolbar controls while their re-render is in flight ─────────────────
    // The buttons a click just switched (the clicked one and every peer the sync functions set to the
    // same state) carry `details-pending` / aria-busy until processRenderQueue has drawn the last
    // diagram of that action. The CSS delays the throb and spinner by 0.2 s, so a fast re-render
    // (cache hit, one small diagram) shows nothing and a slow one is unmistakable. A per-control
    // counter keeps overlapping actions honest: a control stays pending until its last action is done.
    function setPending(elements, pending) {
        for (var i = 0; i < elements.length; i++) {
            var el = elements[i];
            var n = (parseInt(el.getAttribute('data-pending') || '0', 10) || 0) + (pending ? 1 : -1);
            if (n > 0) {
                el.setAttribute('data-pending', String(n));
                el.classList.add('details-pending');
                el.setAttribute('aria-busy', 'true');
            } else {
                el.removeAttribute('data-pending');
                el.classList.remove('details-pending');
                el.removeAttribute('aria-busy');
            }
        }
    }
    function renderWithPending(queue, elements, onAllDone) {
        // the reader's place, kept across what the control draws again (context-menu-script.js, #227)
        if (window.kronikol_readingPlace) window.kronikol_readingPlace.take();
        var els = Array.prototype.slice.call(elements || []);
        setPending(els, true);
        processRenderQueue(queue, function() {
            setPending(els, false);
            if (onAllDone) onAllDone();
        });
    }
    window._renderWithPending = renderWithPending;

    function syncRadioButtons(parent, targetState) {
        parent.querySelectorAll('.details-radio-btn[data-state]').forEach(function(b) {
            if (b.getAttribute('data-state') === targetState) b.classList.add('details-active');
            else b.classList.remove('details-active');
        });
        // Enable/disable dropdown
        parent.querySelectorAll('.truncate-lines-select').forEach(function(sel) {
            sel.disabled = targetState !== 'truncated';
        });
    }

    // Scenario-level: expand/truncate/collapse details (the gear's Payloads, through show)
    window._setAllNotes = function(btn, targetState) {
        var scenario = btn.closest('details.scenario');
        if (!scenario) return;
        // When switching to truncated, read the scenario's dropdown value
        if (targetState === 'truncated') {
            var sel = scenario.querySelector('.truncate-lines-select');
            if (sel) {
                var scenarioLines = parseInt(sel.value, 10) || window._truncateLines;
                var containers = scenario.querySelectorAll('[data-plantuml]');
                containers.forEach(function(c) { c._truncateLines = scenarioLines; });
            }
        }
        showFromControl(scenario, { payloads: targetState });
    };

    // Report-level: expand/truncate/collapse details for all scenarios
    window._setReportDetails = function(targetState) {
        window._detailsDefault = targetState;
        syncRadioButtons(document.querySelector('.toolbar-right'), targetState);
        // Reset all scenario-level radio buttons too, and the scenarios' own choices: the report's holds everywhere
        document.querySelectorAll('details.scenario').forEach(function(sc) {
            sc._detailsChoice = undefined;
            syncRadioButtons(sc, targetState);
        });
        // When switching to truncated at report level, sync container truncate lines from global
        if (targetState === 'truncated') {
            document.querySelectorAll('[data-diagram-type="plantuml"]').forEach(function(c) {
                c._truncateLines = window._truncateLines;
            });
            // Sync scenario dropdowns to match global value
            document.querySelectorAll('.truncate-lines-select').forEach(function(s) {
                s.value = String(window._truncateLines);
            });
        }
        var containers = document.querySelectorAll('[data-plantuml]');
        renderWithPending(buildDetailsQueue(containers, targetState), document.querySelectorAll('.details-radio-btn[data-state="' + targetState + '"]'));
    };

    // Change truncation line count (report-level)
    window._setTruncateLines = function(sel) {
        window._truncateLines = parseInt(sel.value, 10) || window._truncateLinesDefault;
        // Sync all dropdowns (report + scenario level)
        document.querySelectorAll('.truncate-lines-select').forEach(function(s) {
            s.value = String(window._truncateLines);
        });
        // Update per-container truncate lines — include not-yet-decompressed elements
        var allDiagrams = document.querySelectorAll('[data-diagram-type="plantuml"]');
        allDiagrams.forEach(function(c) { c._truncateLines = window._truncateLines; });
        // Only re-render containers that have been decompressed (have data-plantuml)
        var containers = document.querySelectorAll('[data-plantuml]');
        // Force re-render all containers as truncated (even if already truncated — line count changed)
        renderWithPending(buildDetailsQueue(containers, 'truncated', true), document.querySelectorAll('.truncate-lines-select, .details-radio-btn[data-state="truncated"]'));
        // Update report + scenario radio buttons to truncated state, which the scenarios' own choices follow
        syncRadioButtons(document.querySelector('.toolbar-right'), 'truncated');
        document.querySelectorAll('details.scenario').forEach(function(sc) {
            sc._detailsChoice = undefined;
            syncRadioButtons(sc, 'truncated');
        });
    };

    // Change truncation line count (scenario-level, through show)
    window._setScenarioTruncateLines = function(sel) {
        var scenario = sel.closest('details.scenario');
        if (!scenario) return;
        showFromControl(scenario, { lines: parseInt(sel.value, 10) || window._truncateLinesDefault });
    };

    // A toggle says its word alone (5.0.0): whether it is on is its state, aria-pressed, never its label, which stays
    // in the span the generator wrote (it holds the bold width, so switching moves nothing beside it).
    function syncToggleBtn(parent, toggleName, shown) {
        parent.querySelectorAll('.toggle-btn[data-toggle="' + toggleName + '"]').forEach(function(b) {
            b.setAttribute('data-shown', shown ? 'true' : 'false');
            b.setAttribute('aria-pressed', shown ? 'true' : 'false');
            if (shown) b.classList.add('details-active');
            else b.classList.remove('details-active');
        });
    }

    // Report-level: toggle headers for all scenarios
    window._toggleHeaders = function(btn) {
        var shown = btn.getAttribute('data-shown') !== 'true';
        window._headersHidden = !shown;
        syncToggleBtn(document.querySelector('.toolbar-right'), 'headers', shown);
        // every scenario's own choice gives way to the report's, as the filters' do
        document.querySelectorAll('details.scenario').forEach(function(sc) {
            sc._headersHidden = undefined;
            syncToggleBtn(sc, 'headers', shown);
        });
        var containers = document.querySelectorAll('[data-plantuml]');
        renderWithPending(buildHeadersQueue(containers, !shown), document.querySelectorAll('.toggle-btn[data-toggle="headers"]'));
    };

    // Scenario-level: toggle headers for one scenario (through show)
    window._toggleScenarioHeaders = function(btn) {
        var scenario = btn.closest('details.scenario');
        if (!scenario) return;
        showFromControl(scenario, { headers: btn.getAttribute('data-shown') !== 'true' });
    };

    // One queue builder for every diagram filter (5.0.0): the five differ only in the flag they set.
    function buildFilterQueue(containers, flag, showing) {
        var queue = [];
        containers.forEach(function(container) {
            if (container.classList.contains('puml-fragment')) return;
            if (isComponentDiagramContainer(container)) return;
            if (!container._noteOriginalSource) container._noteOriginalSource = container.getAttribute('data-plantuml');
            // A container with no state of its own is drawn again with the new one.
            if (container[flag] !== undefined && !!container[flag] === showing) return;
            container[flag] = showing;
            if (container._truncateLines === undefined) container._truncateLines = window._truncateLines;
            if (!container._noteSteps) container._noteSteps = {};
            // (each diagram's source is built as the queue draws it, so none is filtered or parsed here: that was done
            // twice, and nothing read this copy)
            queue.push({ container: container });
        });
        return queue;
    }

    // One model for every diagram filter (5.0.0, F5): the report's toggle sets the report's state and clears every
    // scenario's own choice, as the report's choice holds everywhere; a scenario's toggle records its choice on the
    // scenario, so the diagrams it draws later take it (scenarioChoice).
    function toggleReportFilter(name, flag, btn) {
        var shown = btn.getAttribute('data-shown') !== 'true';
        window[flag] = shown;
        syncToggleBtn(document.querySelector('.toolbar-right'), name, shown);
        document.querySelectorAll('details.scenario').forEach(function(sc) {
            sc[flag] = undefined;
            syncToggleBtn(sc, name, shown);
        });
        renderWithPending(buildFilterQueue(document.querySelectorAll('[data-plantuml]'), flag, shown),
            document.querySelectorAll('.toggle-btn[data-toggle="' + name + '"]'));
    }

    function toggleScenarioFilter(name, flag, btn) {
        var scenario = btn.closest('details.scenario');
        if (!scenario) return;
        var states = {};
        states[name] = btn.getAttribute('data-shown') !== 'true';
        showFromControl(scenario, states);
    }

    // The report's and each scenario's toggles for assertion notes, step bars, database calls, event calls and setup
    window._toggleAssertions = function(btn) { toggleReportFilter('assertions', '_assertionsVisible', btn); };
    window._toggleScenarioAssertions = function(btn) { toggleScenarioFilter('assertions', '_assertionsVisible', btn); };
    window._toggleSteps = function(btn) { toggleReportFilter('steps', '_stepsVisible', btn); };
    window._toggleScenarioSteps = function(btn) { toggleScenarioFilter('steps', '_stepsVisible', btn); };
    window._toggleDatabases = function(btn) { toggleReportFilter('databases', '_databasesVisible', btn); };
    window._toggleScenarioDatabases = function(btn) { toggleScenarioFilter('databases', '_databasesVisible', btn); };
    window._toggleEvents = function(btn) { toggleReportFilter('events', '_eventsVisible', btn); };
    window._toggleScenarioEvents = function(btn) { toggleScenarioFilter('events', '_eventsVisible', btn); };
    window._toggleSetup = function(btn) { toggleReportFilter('setup', '_setupVisible', btn); };
    window._toggleScenarioSetup = function(btn) { toggleScenarioFilter('setup', '_setupVisible', btn); };

    // ── JSON ⇄ YAML note payload format dropdowns ─────────────────────────────
    // A compact <select> beside the filter toggles, at report and scenario
    // level. The dropdown shows the last bulk command (initially the report's
    // configured default); per-note Y/J clicks deliberately do NOT sync it —
    // same contract as per-note +/− not moving the Details radio.

    function buildNoteFormatQueue(containers, format) {
        var queue = [];
        containers.forEach(function(container) {
            if (container.classList.contains('puml-fragment')) return;
            if (isComponentDiagramContainer(container)) return;
            if (!container._noteOriginalSource) container._noteOriginalSource = container.getAttribute('data-plantuml');
            var noteBlocks = parseNoteBlocks(container._noteOriginalSource);
            if (noteBlocks.length === 0) return;
            if (container._truncateLines === undefined) container._truncateLines = window._truncateLines;
            if (!container._noteSteps) container._noteSteps = {};
            if (setAllNoteFormats(container, format))
                queue.push({ container: container, noteBlocks: noteBlocks });
        });
        return queue;
    }

    // The appearance dropdowns are the same shape as the format one: rebuild every container's
    // source and re-render through renderWithPending, which is the cost the format dropdown already
    // ships (measured on a 110-container report: 4.7s wall, worst main-thread task 223ms, because
    // the renders run in workers).
    function buildNoteAppearanceQueue(containers, applyToContainer) {
        var queue = [];
        containers.forEach(function(container) {
            if (container.classList.contains('puml-fragment')) return;
            if (isComponentDiagramContainer(container)) return;
            if (!container._noteOriginalSource) container._noteOriginalSource = container.getAttribute('data-plantuml');
            var noteBlocks = parseNoteBlocks(container._noteOriginalSource);
            if (noteBlocks.length === 0) return;
            if (container._truncateLines === undefined) container._truncateLines = window._truncateLines;
            if (!container._noteSteps) container._noteSteps = {};
            if (applyToContainer(container))
                queue.push({ container: container, noteBlocks: noteBlocks });
        });
        return queue;
    }

    window._setNoteWidth = function(sel) {
        var mode = sel.value === 'full' ? 'full' : 'default';
        window._noteWidthDefault = mode;
        document.querySelectorAll('.note-width-select').forEach(function(s) { s.value = mode; });
        document.querySelectorAll('[data-diagram-type="plantuml"]').forEach(function(c) { c._noteWidthPreference = mode; });
        renderWithPending(
            buildNoteAppearanceQueue(document.querySelectorAll('[data-plantuml]'),
                function(c) { c._refineNoteWidth = mode === 'full'; return setAllNoteWidths(c, mode); }),
            document.querySelectorAll('.note-width-select'));
    };

    window._setScenarioNoteWidth = function(sel) {
        var scenario = sel.closest('details.scenario');
        if (!scenario) return;
        showFromControl(scenario, { width: sel.value === 'full' ? 'full' : 'default' });
    };

    // Report-level: set the note payload format for all scenarios
    window._setNoteFormat = function(sel) {
        var format = sel.value === 'yaml' ? 'yaml' : 'json';
        // New lazy decompressions follow the last report-level command
        window._noteFormatDefault = format;
        // Sync all dropdowns (report + scenario level)
        document.querySelectorAll('.note-format-select').forEach(function(s) {
            s.value = format;
        });
        // Stamp per-container preference — include not-yet-decompressed
        // elements so a scenario opened later renders straight into the format
        document.querySelectorAll('[data-diagram-type="plantuml"]').forEach(function(c) {
            c._noteFormatPreference = format;
        });
        var containers = document.querySelectorAll('[data-plantuml]');
        renderWithPending(buildNoteFormatQueue(containers, format), document.querySelectorAll('.note-format-select'));
    };

    // Scenario-level: set the note payload format for one scenario (through show)
    window._setScenarioNoteFormat = function(sel) {
        var scenario = sel.closest('details.scenario');
        if (!scenario) return;
        showFromControl(scenario, { format: sel.value === 'yaml' ? 'yaml' : 'json' });
    };

    // ── The page's diagram API: window.kronikol_diagrams (plans/SEARCH_PLAN.md 4.6.5) ─────────────────────────────────────
    // What a scenario's gear, a note's buttons and the way to a search's match do to a diagram, given a name and a promise:
    // whenDrawn, a promise kept once a diagram is drawn for the view it is in; show, a scenario's own toggle states set
    // and its drawn diagrams drawn again once; openNote, a note put in a state through the render queue, or seeded for a
    // diagram's first drawing; findNote and findMessage, the drawn note and message a place in the source names. The gear
    // and the note buttons go through them, so there is one way to do each.

    // ── One redraw for what one task changes ──
    // A state is changed at once, where anything reads it; the diagrams it changes are drawn again together once the task
    // that changed them is done, in one queue run, so what show and openNote change in one task is one redraw. A diagram
    // waiting here counts as being drawn (whenDrawn), and the controls that asked show as busy from the click on, as
    // renderWithPending's do. The promise is kept once the queue has drawn them, with the batch, which says whether a
    // diagram's drawing failed.
    var redrawBatch = null;
    function redrawLater(items, pending, restore) {
        var batch = redrawBatch;
        if (!batch) {
            batch = redrawBatch = { items: [], pending: [], waiting: [], failed: function(c) {
                return batch.items.some(function(item) { return item.container === c && !!item.failed; });
            } };
            Promise.resolve().then(function() { flushRedraws(batch); });
        }
        items.forEach(function(add) {
            var item = null;
            for (var i = 0; i < batch.items.length && !item; i++) if (batch.items[i].container === add.container) item = batch.items[i];
            if (!item) {
                item = { container: add.container, restore: [] };
                batch.items.push(item);
                add.container._kBatched = (add.container._kBatched || 0) + 1;
            }
            if (restore) item.restore.push(restore);
        });
        if (pending) {
            var controls = Array.prototype.slice.call(pending);
            setPending(controls, true);
            Array.prototype.push.apply(batch.pending, controls);
        }
        return new Promise(function(resolve) { batch.waiting.push(function() { resolve(batch); }); });
    }
    function flushRedraws(batch) {
        if (redrawBatch === batch) redrawBatch = null;
        batch.items.forEach(function(item) { item.container._kBatched--; });
        // a copy: the queue takes its items out as it draws them, and the batch is asked afterwards which of them failed
        processRenderQueue(batch.items.slice(), function() {
            setPending(batch.pending, false);
            batch.waiting.forEach(function(keep) { keep(); });
        });
    }

    // ── show(scenario, states) ──
    // A scenario's own toggle states, the ones its gear shows, never the report's: { databases, events, assertions, steps,
    // setup, headers } true or false (shown or hidden), payloads ('expanded', 'truncated' or 'collapsed'), lines (the line
    // limit, which picks Truncated), format ('json' or 'yaml') and width ('default' or 'full'). Each is recorded on the
    // scenario, where its diagrams drawn later read it, shown in its gear, and its drawn diagrams are drawn again, all of
    // them once. The promise is kept, once they are drawn, with the names of the states that were not so already.
    var SCENARIO_FILTERS = { assertions: '_assertionsVisible', steps: '_stepsVisible', databases: '_databasesVisible',
        events: '_eventsVisible', setup: '_setupVisible' };
    function gearValue(scenario, cls, otherwise) {
        var sel = scenario.querySelector('.' + cls);
        return sel ? sel.value : String(otherwise);
    }
    function show(scenario, states) {
        states = states || {};
        if (!scenario || !scenario.querySelectorAll) return Promise.resolve([]);
        var drawn = scenario.querySelectorAll('[data-plantuml]');
        var every = scenario.querySelectorAll('[data-diagram-type="plantuml"]');
        var changed = [], queue = [], pending = [];
        function take(items, controls) {
            Array.prototype.push.apply(queue, items);
            Array.prototype.push.apply(pending, Array.prototype.slice.call(controls));
        }
        // the format and the width first: whether a note is longer than its limit counts the lines it shows
        var format = states.format === 'yaml' || states.format === 'json' ? states.format : null;
        if (format) {
            if (gearValue(scenario, 'note-format-select', window._noteFormatDefault) !== format) changed.push('format');
            every.forEach(function(c) { c._noteFormatPreference = format; });
            scenario.querySelectorAll('.note-format-select').forEach(function(s) { s.value = format; });
            take(buildNoteFormatQueue(drawn, format), scenario.querySelectorAll('.note-format-select'));
        }
        var width = states.width === 'full' || states.width === 'default' ? states.width : null;
        if (width) {
            if (gearValue(scenario, 'note-width-select', window._noteWidthDefault) !== width) changed.push('width');
            every.forEach(function(c) { c._noteWidthPreference = width; });
            scenario.querySelectorAll('.note-width-select').forEach(function(s) { s.value = width; });
            take(buildNoteAppearanceQueue(drawn, function(c) { c._refineNoteWidth = width === 'full'; return setAllNoteWidths(c, width); }),
                scenario.querySelectorAll('.note-width-select'));
        }
        if (states.headers !== undefined) {
            var headers = !!states.headers;
            if (scenarioChoice(scenario, '_headersHidden') === headers) changed.push('headers');
            scenario._headersHidden = !headers;
            syncToggleBtn(scenario, 'headers', headers);
            take(buildHeadersQueue(drawn, !headers), scenario.querySelectorAll('.toggle-btn[data-toggle="headers"]'));
        }
        Object.keys(SCENARIO_FILTERS).forEach(function(name) {
            if (states[name] === undefined) return;
            var flag = SCENARIO_FILTERS[name], on = !!states[name];
            if (scenarioChoice(scenario, flag) !== on) changed.push(name);
            scenario[flag] = on;
            syncToggleBtn(scenario, name, on);
            take(buildFilterQueue(drawn, flag, on), scenario.querySelectorAll('.toggle-btn[data-toggle="' + name + '"]'));
        });
        // the line limit is Truncated's, so it picks Truncated, and draws every diagram again at the new limit
        var scenarioLines = parseInt(states.lines, 10) > 0 ? parseInt(states.lines, 10) : 0;
        if (scenarioLines) {
            if (gearValue(scenario, 'truncate-lines-select', window._truncateLines) !== String(scenarioLines)) changed.push('lines');
            every.forEach(function(c) { c._truncateLines = scenarioLines; });
            scenario.querySelectorAll('.truncate-lines-select').forEach(function(s) { s.value = String(scenarioLines); });
        }
        var payloads = ['expanded', 'truncated', 'collapsed'].indexOf(states.payloads) >= 0 ? states.payloads
            : scenarioLines ? 'truncated' : null;
        if (payloads) {
            if (scenarioDetails(scenario) !== payloads) changed.push('payloads');
            scenario._detailsChoice = payloads;
            syncRadioButtons(scenario, payloads);
            take(buildDetailsQueue(drawn, payloads, payloads === 'truncated' && !!scenarioLines),
                scenario.querySelectorAll(scenarioLines ? '.truncate-lines-select, .details-radio-btn[data-state="truncated"]'
                    : '.details-radio-btn[data-state="' + payloads + '"]'));
        }
        return redrawLater(queue, pending).then(function() { return changed; });
    }
    // A scenario's own control in its settings: the reader's place is kept across what it draws again, as a report
    // control's is (renderWithPending, #227). Not by show itself, which the search's way to a match also calls, and which
    // scrolls to the match once its redraw is done.
    function showFromControl(scenario, states) {
        if (window.kronikol_readingPlace) window.kronikol_readingPlace.take();
        return show(scenario, states);
    }

    // ── whenDrawn(host, { timeout, signal }) ──
    // A promise kept with true once a diagram is drawn for the view it is in: a sequence diagram once it and every part of
    // it are drawn and no drawing of it is waiting or in flight, a flame view once its bars are; with false once it is
    // taken off the page, after the timeout (60 s unless given) or when the signal aborts. It draws nothing: a diagram is
    // drawn as it comes near the window, so it is kept only for a diagram brought near. Not svg[data-k-roles], which the
    // role pass sets on a sequence diagram alone, and only once it is laid out. A diagram with a wide note is drawn again
    // once painted, by the pass that fits it to its column (refineNoteWidth), which waits for the drawing to end first
    // (_refineWaiting): it is drawn once that pass has drawn it.
    function ownerOf(el) {
        return el && el.classList && el.classList.contains('puml-fragment') && el.parentElement ? el.parentElement : el;
    }
    function isDrawn(el) {
        if (el.classList.contains('iflow-flame') || el.classList.contains('iflow-sequential-tests')
            || el.getAttribute('data-diagram-type') === 'flamechart') return el.dataset.flameRendered === '1' && el.childElementCount > 0;
        // drawn when the report was written
        if (el.classList.contains('plantuml-inline-svg')) return true;
        if (el.dataset.rendered !== '1' || el._noteRendering || el._kQueued > 0 || el._kBatched > 0 || el._lineUpPending > 0
            || el._refineWaiting > 0) return false;
        var parts = el.querySelectorAll(':scope > .puml-fragment');
        for (var i = 0; i < parts.length; i++) {
            if (parts[i].dataset.rendered !== '1' || parts[i].classList.contains('puml-fragment-new')) return false;
        }
        return true;
    }
    var drawnWaiters = [], drawnTick = 0;
    function checkDrawn() {
        drawnTick = 0;
        var now = Date.now();
        drawnWaiters = drawnWaiters.filter(function(w) {
            var v = !w.el.isConnected ? false : isDrawn(w.el) ? true : now >= w.until || (w.signal && w.signal.aborted) ? false : null;
            if (v === null) return true;
            w.keep(v);
            return false;
        });
        if (drawnWaiters.length) drawnTick = setTimeout(checkDrawn, 50);
    }
    function whenDrawn(host, options) {
        options = options || {};
        var el = ownerOf(host);
        if (!el || !el.classList) return Promise.resolve(false);
        var timeout = typeof options.timeout === 'number' ? options.timeout : 60000;
        return new Promise(function(keep) {
            drawnWaiters.push({ el: el, until: Date.now() + timeout, signal: options.signal, keep: keep });
            if (!drawnTick) drawnTick = setTimeout(checkDrawn, 0);
        });
    }

    // ── openNote(host, i, { state, format, width }) ──
    // Note i, by its index in the original source (the index _noteIndices.original holds), put in a state: 'collapsed',
    // 'truncated' (drawn whole when it is no longer than its limit, as its buttons do) or 'expanded'; shown as 'json' or
    // 'yaml'; at the 'default' or the 'full' width. Through the render queue, which waits for drawings in flight; with
    // whatever else this task changes in one redraw. For a diagram not drawn yet the state is seeded for its first drawing,
    // which would otherwise give every note the report's state, so the diagram is drawn once. The promise is kept with true
    // once the note is drawn so (or seeded), with false for a note the diagram does not have, a YAML view its payload has
    // not, or a drawing that failed.
    function noteStepFor(owner, i, state, rawLines) {
        if (state === 'collapsed') return 0;
        if (state === 'expanded') return 2;
        return isLongNote(activeNoteContentLines(owner, i, rawLines), owner._truncateLines, owner._headersHidden) ? 1 : 2;
    }
    function openNote(host, i, options) {
        options = options || {};
        var owner = ownerOf(host);
        i = typeof i === 'number' ? i : parseInt(i, 10);
        if (!owner || !owner.classList || !(i >= 0) || isComponentDiagramContainer(owner)) return Promise.resolve(false);
        if (!owner._kPreProcessed) {
            var seed = owner._noteSeed || (owner._noteSeed = {}), s = seed[i] || (seed[i] = {});
            if (options.state) s.state = options.state;
            if (options.format) s.format = options.format;
            if (options.width) s.width = options.width;
            return Promise.resolve(true);
        }
        var source = owner._noteOriginalSource;
        var block = source ? parseNoteBlocks(source)[i] : null;
        if (!block) return Promise.resolve(false);
        if (options.format === 'yaml' && !(ensureNoteFormatEligible(owner, i, block.contentLines) && ensureNoteYamlLines(owner, i)))
            return Promise.resolve(false);
        // each changes the state at once and adds the diagram to this task's redraw: the format first, as the step counts
        // the lines the note shows
        var waits = [];
        if (options.format === 'yaml' || options.format === 'json') waits.push(setNoteFormat(owner, i, options.format));
        if (options.width === 'full' || options.width === 'default') {
            var g = findNote(owner, i);
            waits.push(setNoteWidth(owner, i, options.width, g ? getNoteBBox(g).width : 0));
        }
        if (options.state === 'collapsed' || options.state === 'truncated' || options.state === 'expanded')
            waits.push(setNoteState(owner, i, noteStepFor(owner, i, options.state, block.contentLines)));
        return Promise.all(waits).then(function(drawn) {
            return drawn.every(function(v) { return v !== false; });
        });
    }
    // A seed's format and width, at the first drawing before its steps; true when a note was widened, for the pass that
    // fits its width once the diagram is drawn.
    function seedNoteLooks(el, seed, blocks) {
        var widened = false;
        for (var k in seed) {
            var i = +k, f = seed[k].format, w = seed[k].width;
            if (!blocks[i]) continue;
            if (f === 'json' || (f === 'yaml' && ensureNoteFormatEligible(el, i, blocks[i].contentLines) && ensureNoteYamlLines(el, i))) {
                if (!el._noteFormats) el._noteFormats = {};
                el._noteFormats[i] = f;
            }
            if (w === 'full' || w === 'default') {
                if (!el._noteWidths) el._noteWidths = {};
                if (w === 'full' && !el._noteWidthPx) el._noteWidthPx = computeNoteWidthTarget(el, 0);
                el._noteWidths[i] = w;
                widened = widened || w === 'full';
            }
        }
        return widened;
    }
    function seedNoteSteps(el, seed, blocks) {
        for (var k in seed) {
            var i = +k, state = seed[k].state;
            if (blocks[i] && (state === 'collapsed' || state === 'truncated' || state === 'expanded'))
                el._noteSteps[i] = noteStepFor(el, i, state, blocks[i].contentLines);
        }
    }

    // ── findNote(host, i) ──
    // The note drawn for note i of the original source, in whichever part holds it: the note's group as _findNoteGroups
    // gives it ({ paths, texts }), with its svg, its part (the diagram itself when it is drawn whole) and its chunks, every
    // part's piece of a note the page cut across parts. Null for a note not drawn (its call filtered out). A part whose
    // buttons wait for it to come near is decorated first: the decoration is what gives a drawn note its index.
    function drawnParts(owner) {
        var parts = owner.querySelectorAll(':scope > .puml-fragment:not(.puml-fragment-new)');
        return parts.length ? Array.prototype.slice.call(parts) : [owner];
    }
    function findNote(host, i) {
        var owner = ownerOf(host);
        if (!owner || !owner.querySelectorAll) return null;
        i = typeof i === 'number' ? i : parseInt(i, 10);
        var found = null, chunks = [];
        drawnParts(owner).forEach(function(part) {
            if (part._kDecorate) decorateNow(part);
            var svg = part.querySelector(':scope > svg');
            if (!svg) return;
            findNoteGroups(svg).forEach(function(g) {
                var ix = g.paths[0] && g.paths[0]._noteIndices;
                if (!ix || ix.original !== i) return;
                g.svg = svg;
                g.part = part;
                chunks.push(g);
                if (!found) found = g;
            });
        });
        if (found) found.chunks = chunks;
        return found;
    }

    // ── findMessage(host, label, n) ──
    // The drawn message (its g.message) of the n-th statement of the diagram's original source whose label reads as
    // `label`'s: a statement (whose label is taken) or the label itself. Counted in the original source, so a statement
    // keeps its n whatever the filters leave out; null for one they leave out, and for n past the last. The filters are
    // run over the original with each such statement marked, to see which of them are drawn, and the drawn ones are
    // counted part by part in the parts' sources, then found among each part's messages in source-line order, by the
    // label they draw. No map of lines through the source's transforms is kept: the note states touch only notes, the
    // filters only drop lines, and the parts take the lines in order. Read once the diagram is drawn (whenDrawn).
    var STATEMENT_MARK = '\u0000';
    function eachStatement(source, fn) {
        var lines = source.split('\n'), inNote = false, inStyle = false;
        for (var i = 0; i < lines.length; i++) {
            var t = lines[i].trim();
            if (inStyle) { if (/^<\/style>/.test(t)) inStyle = false; continue; }
            if (inNote) { if (/^end ?(?:note|hnote|rnote)$/.test(t) || t === 'endnote') inNote = false; continue; }
            if (/^<style\s*>/.test(t)) { inStyle = !/<\/style>/.test(t); continue; }
            if (/^(?:note|hnote|rnote)\b/.test(t) && t.indexOf(':') < 0) { inNote = true; continue; }
            fn(t, i, lines);
        }
        return lines;
    }
    // A message as drawn: its texts without white space, the number autonumber draws before its label left out.
    function drawnReading(g, numbered) {
        var texts = g.getElementsByTagName('text'), out = '';
        for (var k = 0; k < texts.length; k++) {
            if (k === 0 && numbered && texts[k].parentNode === g && /^\s*\d+\s*$/.test(texts[k].textContent)) continue;
            out += texts[k].textContent;
        }
        return out.replace(/[\s​]+/g, '');
    }
    function findMessage(host, label, n) {
        var owner = ownerOf(host);
        if (!owner || !owner.querySelectorAll) return null;
        n = n > 0 ? Math.floor(n) : 0;
        var asStatement = labelOf(label);
        var reading = asStatement !== null ? asStatement : readLabel(label == null ? '' : String(label));
        var source = owner._noteOriginalSource || owner.getAttribute('data-plantuml');
        if (!reading || !source) return null;
        var marks = [];
        var lines = eachStatement(source, function(t, i) { if (labelOf(t) === reading) marks.push(i); });
        if (n >= marks.length) return null;
        // marked after a space, which every filter's reading of a call's end takes as its end
        var marked = lines.slice();
        marks.forEach(function(at, k) { marked[at] = lines[at] + ' ' + STATEMENT_MARK + k + STATEMENT_MARK; });
        var kept = applyFilters(marked.join('\n'), owner);
        var before = 0;
        for (var k = 0; k < n; k++) if (kept.indexOf(STATEMENT_MARK + k + STATEMENT_MARK) >= 0) before++;
        if (kept.indexOf(STATEMENT_MARK + n + STATEMENT_MARK) < 0) return null;
        var parts = drawnParts(owner);
        for (var p = 0; p < parts.length; p++) {
            var partSource = parts[p].getAttribute('data-plantuml') || '', count = 0;
            eachStatement(partSource, function(t) { if (labelOf(t) === reading) count++; });
            if (before >= count) { before -= count; continue; }
            var svg = parts[p].querySelector(':scope > svg');
            if (!svg) return null;
            var numbered = /^\s*autonumber\b(?!\s+(?:stop|off)\b)/m.test(partSource);
            var drawn = Array.prototype.filter.call(svg.querySelectorAll('g.message'), function(g) { return g.childElementCount > 0; });
            var lineOf = function(g) { var v = parseInt(g.getAttribute('data-source-line'), 10); return v >= 0 ? v : -1; };
            var ordered = drawn.every(function(g) { return lineOf(g) >= 0; })
                ? drawn.map(function(g, k) { return { g: g, k: k }; })
                    .sort(function(a, b) { return (lineOf(a.g) - lineOf(b.g)) || (a.k - b.k); }).map(function(m) { return m.g; })
                : drawn;
            var same = ordered.filter(function(g) { return drawnReading(g, numbered) === reading; });
            return same[before] || null;
        }
        return null;
    }

    // ── hiddenBy(host, line) ──
    // The toggles of a scenario's gear whose filter leaves line `line` (from 0) of the diagram's original source out of
    // the picture, as show names them (databases, events, assertions, steps, setup); none when every filter keeps it. The
    // filters only drop lines, so the lines one keeps are found in order in what it gives back.
    function hiddenBy(host, line) {
        var owner = ownerOf(host);
        var source = owner && (owner._noteOriginalSource || owner.getAttribute('data-plantuml'));
        if (!source || !(line >= 0)) return [];
        var lines = source.split('\n');
        if (line >= lines.length) return [];
        var out = [];
        [['databases', stripDatabaseCalls], ['events', stripEventCalls], ['assertions', stripAssertionNotes],
            ['steps', stripStepDelimiters], ['setup', stripSetup]].forEach(function(f) {
            var kept = f[1](source).split('\n'), k = 0, gone = true;
            for (var i = 0; i <= line; i++) {
                if (k < kept.length && kept[k] === lines[i]) { k++; if (i === line) gone = false; }
            }
            if (gone) out.push(f[0]);
        });
        return out;
    }
    // ── labelOf(statement) ──
    // How a message statement's label reads once the engine has drawn it, which findMessage compares: a link as its text
    // (its target when it has none), a code point as its character, a creole escape as what it escapes, a tag, an
    // emphasis mark and a written line break as nothing, and no white space, as the engine draws each word and each
    // space as a text of its own. '' for a message with no label; null for a line that is no message (a note's line, a
    // declaration, a block, a step bar, a comment).
    var MESSAGE_STATEMENT = /^&?\s*(?:"[^"]*"|[\w.@]+|\[|\])\s*(?:[ox]?<{1,2}[-.=]{1,2}(?:\[[^\]]*\])?[-.=]{0,2}[>\\\/]{0,2}[ox]?|[-.=]{1,2}(?:\[[^\]]*\])?[-.=]{0,2}(?:>{1,2}|[\\\/]{1,2})[ox]?)\s*(?:"[^"]*"|[\w.@]+|\[|\])\s*(?:\+\+|--|\*\*|!!)?\s*(?::(.*))?$/;
    var LABEL_PIECE = /\[\[([^\]]*)\]\]|~([\/*_\-"\[<#=])|<U\+([0-9A-Fa-f]{4,6})>|<\/?[A-Za-z][^<>]*>|\*\*|\/\/|""|__|--|~~|\\n/g;
    var LINK_PIECE = /~([\/*_\-"\[<#=])|<U\+([0-9A-Fa-f]{4,6})>|<\/?[A-Za-z][^<>]*>|\\n/g;
    function codePointText(m, hex) {
        var cp = parseInt(hex, 16);
        if (cp === 0x200b) return '';
        if ((cp >= 0xd800 && cp <= 0xdfff) || cp > 0x10ffff) return m;
        return String.fromCodePoint(cp);
    }
    // a link's text is drawn as written: its escapes and code points read, and no emphasis (a URL's // is no italics)
    function readLink(inner) {
        var m = /^\s*([^\s{]*)(?:\{[^}]*\})?\s*([\s\S]*)$/.exec(inner);
        var shown = m ? (m[2] || m[1]) : inner;
        return shown.replace(LINK_PIECE, function(p, escaped, hex) {
            if (escaped !== undefined) return escaped;
            if (hex !== undefined) return codePointText(p, hex);
            return '';
        });
    }
    function readLabel(label) {
        return String(label).replace(LABEL_PIECE, function(p, link, escaped, hex) {
            if (link !== undefined) return readLink(link);
            if (escaped !== undefined) return escaped;
            if (hex !== undefined) return codePointText(p, hex);
            return '';
        }).replace(/[\s​]+/g, '');
    }
    function labelOf(statement) {
        var t = String(statement == null ? '' : statement).trim();
        if (!t || t.charAt(0) === "'") return null;
        var m = MESSAGE_STATEMENT.exec(t);
        return m ? readLabel(m[1] || '') : null;
    }

    window.kronikol_diagrams = {
        whenDrawn: whenDrawn,
        show: show,
        openNote: openNote,
        findNote: findNote,
        findMessage: findMessage,
        hiddenBy: hiddenBy,
        labelOf: labelOf
    };
})();
</script>