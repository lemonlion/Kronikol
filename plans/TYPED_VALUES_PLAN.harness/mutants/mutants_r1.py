# The rules of the first release, each broken once. Every mutant is compiled into one engine behind MUTANT=<n>, so a run costs no build.
# usage: mutants_r1.py <worktree> on|off|count      (off restores the files; run mutants.sh between the two)
import os, re, shutil, sys
root, mode = sys.argv[1], sys.argv[2]
Q = root + '/src/Kronikol/Query/'
M = [  # file, what stands there, what stands there with the mutant in it ({M} is "this mutant is on")
('ExactNumber', 'Digits.Length <= _point || _sign == 0;', '({M} ? Digits.Length < _point : Digits.Length <= _point) || _sign == 0;'),
('ExactNumber', "(whole > 1 && text[i] == '0')", "(!{M} && whole > 1 && text[i] == '0')"),
('ExactNumber', "var i = text.StartsWith('-') ? 1 : 0;", "var i = !{M} && text.StartsWith('-') ? 1 : 0;"),
('ExactNumber', 'return fraction > 0 && i + 1 + fraction == text.Length;', 'return ({M} || fraction > 0) && i + 1 + fraction == text.Length;'),
('ExactNumber', "sign = text[i++] == '-' ? -1 : 1;", "sign = text[i++] == '-' && !{M} ? -1 : 1;"),
('ExactNumber', '            if (down)\n', '            if (down && !{M})\n'),
('ExactNumber', "fraction = fraction.TrimEnd('0');", "fraction = {M} ? fraction : fraction.TrimEnd('0');"),
('ExactNumber', "            whole = whole.TrimEnd('0');", "            whole = {M} ? whole : whole.TrimEnd('0');"),
('ExactNumber', 'point = significant.Length - fraction.Length;', 'point = {M} ? 0 : significant.Length - fraction.Length;'),
('ExactNumber', "whole = whole.TrimStart('0');", "whole = {M} ? whole : whole.TrimStart('0');"),
('ExactNumber', 'return _sign * (_point != other._point', 'return ({M} ? 1 : _sign) * (_point != other._point'),
('ExactNumber', '_point.CompareTo(other._point) :', '({M} ? other._point.CompareTo(_point) : _point.CompareTo(other._point)) :'),
('ExactNumber', 'return Digits.Length <= 28 && _point <= 28', 'return ({M} || Digits.Length <= 28) && _point <= 28'),
('Instant', '(west ? -60 : 60)', '(west != {M} ? -60 : 60)'),
('Instant', '(hours * 60 + minutes) *', '(hours * 60 + ({M} ? 0 : minutes)) *'),
('Instant', 'new Instant(seconds - offset, fraction, zoned: true, offset)', 'new Instant(seconds - offset, fraction, zoned: true, {M} ? 0 : offset)'),
('Instant', '(!(Next(\'.\') || Next(\',\')) || Fraction', '(!(Next(\'.\') || !{M} && Next(\',\')) || Fraction'),
('Instant', "        Next(' ');\n        var west", "        if (!{M}) Next(' ');\n        var west"),
('Instant', '|| Word("UTC") ||', '|| Word("UTC") && !{M} ||'),
('Instant', 'if (at != text.Length && !IsZoneName(text.AsSpan(at)))', 'if (at != text.Length && ({M} || !IsZoneName(text.AsSpan(at))))'),
('Instant', "rest is ['[', .., ']'] ||", "rest is ['[', .., ']'] && !{M} ||"),
('Instant', "!rest[1..].ContainsAnyExceptInRange('A', 'Z')", "({M} || !rest[1..].ContainsAnyExceptInRange('A', 'Z'))"),
('Instant', 'day.IsDay && _seconds + _offset - day._seconds', 'day.IsDay && _seconds + ({M} ? 0 : _offset) - day._seconds'),
('Instant', 'day._seconds is >= 0 and < SecondsOfADay;', 'day._seconds is >= 0 and < SecondsOfADay || {M} && day.IsDay && _seconds + _offset - day._seconds is >= SecondsOfADay and < 2 * SecondsOfADay;'),
('Instant', ': CompareTo(other) != OnItsClock()', ': !{M} && CompareTo(other) != OnItsClock()'),
('Instant', '_seconds.CompareTo(other._seconds) : Math.Sign(', '_seconds.CompareTo(other._seconds) : {M} ? 0 : Math.Sign('),
('Instant', '        if (rest < 0)\n', '        if (rest < 0 && !{M})\n'),
('Instant', '<= 14 * 3600', '<= ({M} ? 1 : 14) * 3600'),
('Instant', '&& Math.Abs(_seconds', '&& ({M} ? 0 : 1) * Math.Abs(_seconds'),
('Instant', '? one != two &&', '? (one != two || {M}) &&'),
('Instant', '|| hour > 23 ||', '|| hour > 23 && !{M} ||'),
('Instant', 'day > DateTime.DaysInMonth(year, month)', 'day > ({M} ? 28 : DateTime.DaysInMonth(year, month))'),
('Instant', 'instant = new Instant(seconds, "", zoned: null);', 'instant = new Instant(seconds, "", zoned: {M} ? false : null);'),
('Instant', 'instant = new Instant(seconds, fraction, zoned: false);', 'instant = new Instant(seconds, fraction, zoned: {M});'),
('ScalarValue', "number.AsSpan().ContainsAny('.', 'e', 'E');", "{M} || number.AsSpan().ContainsAny('.', 'e', 'E');"),
('ScalarValue', "ContainsAny('.', 'e', 'E');", "ContainsAny('.', {M} ? '.' : 'e', {M} ? '.' : 'E');"),
('ScalarValue', '(Type == "double" ||', '(Type == "double" && !{M} ||'),
('ScalarValue', '(Type is null && WritesADouble(Text))', '((Type is null || {M}) && WritesADouble(Text))'),
('ScalarValue', '&& double.IsFinite(value) && value != 0 ? value : null;', '&& ({M} || double.IsFinite(value)) && value != 0 ? value : null;'),
('ScalarValue', '&& value != 0 ? value : null;', '&& ({M} || value != 0) ? value : null;'),
('ScalarValue', 'Kind == JsonValueKind.String && Type != "date";', 'Kind == JsonValueKind.String && ({M} || Type != "date");'),
('ScalarValue', 'instant = _moment.GetValueOrDefault();', 'if ({M} && _moment is not null) return Instant.TryParse(Text, out instant);\n        instant = _moment.GetValueOrDefault();'),
('ScalarValue', 'if (element.GetPropertyCount() != 1)', 'if ({M} ? element.GetPropertyCount() < 1 : element.GetPropertyCount() != 1)'),
('ScalarValue', 'Unwrap(element, string.Equals(', 'Unwrap(element, {M} || string.Equals('),
('ScalarValue', '"$oid" => new(JsonValueKind.String, text, "objectId")', '"$oid" => new(JsonValueKind.String, text, {M} ? null : "objectId")'),
('ScalarValue', 'Type is null or "string";', 'Type is null || Type == "string" && !{M};'),
('ScalarValue', '"NULL" when dynamoDb && value.ValueKind == JsonValueKind.True', '"NULL" when dynamoDb && ({M} || value.ValueKind == JsonValueKind.True)'),
('ScalarValue', 'value.ValueKind == JsonValueKind.Number ? value.GetRawText()\n', 'value.ValueKind == JsonValueKind.Number && !{M} ? value.GetRawText()\n'),
('ScalarValue', '&& wrapped.Type == "long" ? wrapped.Text', '&& wrapped.Type == ({M} ? "int" : "long") ? wrapped.Text'),
('ScalarValue', 'readText && IsText && ExactNumber.IsPlainAmount(Text)', 'readText && IsText && ({M} || ExactNumber.IsPlainAmount(Text))'),
('ScalarValue', '((Type == "date" || (readText && IsText))', '((Type == "date" && !{M} || (readText && IsText))'),
('WhereClause', 'scalar.TryNumber(readText: !LiteralQuoted, out var own)', 'scalar.TryNumber(readText: {M} || !LiteralQuoted, out var own)'),
('WhereClause', 'scalar.TryInstant(readText: !LiteralQuoted, out var moment)', 'scalar.TryInstant(readText: {M} || !LiteralQuoted, out var moment)'),
('WhereClause', '(!IsEquality || order == 0 != (asText == 0))', '({M} || !IsEquality || order == 0 != (asText == 0))'),
('WhereClause', 'if (scalar.IsText && (', 'if (({M} || scalar.IsText) && ('),
('WhereClause', '            _unreadText |= scalar.IsText;\n', '            _unreadText |= scalar.IsText || {M};\n'),
('WhereClause', '_unreadText ? "; quote', '_unreadText && !{M} ? "; quote'),
('WhereClause', 'moment.FallsOn(instant) && Holds(order) != Holds(0)', 'moment.FallsOn(instant) && ({M} || Holds(order) != Holds(0))'),
('WhereClause', 'literal.ToLowerInvariant() is "null" or "true" or "false"', '!{M} && literal.ToLowerInvariant() is "null" or "true" or "false"'),
('QueryCommand.NumberGrep', '&& !(a.Value == b.Value &&', '&& !(!{M} && a.Value == b.Value &&'),
('QueryCommand.NumberGrep', '(ScalarValue.WritesADouble(a.Text) || ScalarValue.WritesADouble(b.Text))', '({M} || ScalarValue.WritesADouble(a.Text) || ScalarValue.WritesADouble(b.Text))'),
('WhereClause', '(IsEquality ? "; ~ finds', '(IsEquality != {M} ? "; ~ finds'),
('WhereClause', '(_instant.Value.IsDay ? "day" : "time")', '(_instant.Value.IsDay != {M} ? "day" : "time")'),
('WhereClause', 'oneText || written is null ?', 'oneText || {M} || written is null ?'),
('WhereClause', 'if (SecondComparison()', 'if (!{M} && SecondComparison()'),
('WhereClause', 'IsEquality || (LiteralIsText && scalar.HoldsText);', 'IsEquality || (LiteralIsText && (scalar.HoldsText || {M}));'),
('WhereClause', '            return Operator == "!=";\n', '            return Operator == "!=" && !{M};\n'),
('WhereClause', 'if (!IsEquality || LiteralQuoted || !string.Equals(Literal, "null", StringComparison.OrdinalIgnoreCase))', 'if (!IsEquality || LiteralQuoted || !string.Equals(Literal, "null", {M} ? StringComparison.Ordinal : StringComparison.OrdinalIgnoreCase))'),
('WhereClause', '&& (JsonText.Same(value.Element, json)\n', '&& (!{M} && JsonText.Same(value.Element, json)\n'),
('WhereClause', '|| string.Equals(value.Compact()', '|| !{M} && string.Equals(value.Compact()'),
('WhereClause', 'return (asText == 0 || SameJson(value, json))', 'return (asText == 0 && !{M} || SameJson(value, json))'),
('WhereClause', 'if (!quoted && op is "<" or', 'if (!{M} && !quoted && op is "<" or'),
('WhereClause', 'if (text.AsSpan(i).StartsWith("[\'")', 'if (!{M} && text.AsSpan(i).StartsWith("[\'")'),
('WhereClause', '_wayIn ??= WayInto(value.Element, category);', '_wayIn = {M} ? WayInto(value.Element, category) : _wayIn ?? WayInto(value.Element, category);'),
('WhereClause', '            if (moment.ZoneCouldDecide(instant))\n', '            if (moment.ZoneCouldDecide(instant) && !{M})\n'),
('WhereClause', 'yield return _instant!.Value.LacksZone\n', 'yield return _instant!.Value.LacksZone != {M}\n'),
('../JsonText', "json.AsSpan().ContainsAnyInRange('\\ud800', '\\udfff') ?", "json.AsSpan().ContainsAnyInRange('\\ud800', '\\udfff') && !{M} ?"),
('PathEngine', 'case JsonValueKind.Object when ScalarValue.TryRead(element, category, out var wrapped):', 'case JsonValueKind.Object when ScalarValue.TryRead(element, {M} ? null : category, out var wrapped):'),
('PathEngine', 'if (depth >= maxDepth || element.GetPropertyCount() == 0)', 'if (depth >= maxDepth || !{M} && element.GetPropertyCount() == 0)'),
('PathEngine', 'public string Compact() => IsContainer ?', 'public string Compact() => {M} ? Row() : IsContainer ?'),
('PathEngine', "|| char.IsWhiteSpace(name[^1])", "|| !{M} && char.IsWhiteSpace(name[^1])"),
('PathEngine', '|| name.EndsWith("()", StringComparison.Ordinal)', '|| !{M} && name.EndsWith("()", StringComparison.Ordinal)'),
('QueryCommand.Values', '                    if (scalar.IsText)\n', '                    if (scalar.IsText || {M})\n'),
('QueryCommand.Values', 'size is > 0 and < 0.1m && decimals < 28;', 'size is > 0 and < 0.1m && decimals < 28 && !{M};'),
('QueryCommand.Values', '            if (held)\n', '            if (held && !{M})\n'),
('QueryCommand.Values', 'scalar.TryNumber(readText: true, out var number)', 'scalar.TryNumber(readText: !{M}, out var number)'),
('QueryCommand.NumberGrep', '&& one.IsWhole && other.IsWhole && !one.Equals(other)\n', '&& one.IsWhole && other.IsWhole && !one.Equals(other) && !{M}\n'),
('QueryCommand.NumberGrep', '&& one.IsWhole && other.IsWhole', '&& ({M} || one.IsWhole && other.IsWhole)'),
('QueryCommand.Payloads', 'entry.Hash, call?.DependencyCategory, "without --keys for all"', 'entry.Hash, {M} ? null : call?.DependencyCategory, "without --keys for all"'),
('QueryCommand.Shared', 'clause.Evaluate(document.RootElement, target.DependencyCategory)', 'clause.Evaluate(document.RootElement, {M} ? null : target.DependencyCategory)'),
# Half a character in a body: what JsonText makes of it, and then each place that reads one, put back to .NET's own reader.
('../JsonText', 'using var spelled = Spelled(value.GetRawText());', 'using var spelled = {M} ? JsonDocument.Parse(Readable(value.GetRawText())) : Spelled(value.GetRawText());'),
('../JsonText', 'using var readable = JsonDocument.Parse(Readable(text.GetRawText()));', 'using var readable = {M} ? Spelled(text.GetRawText()) : JsonDocument.Parse(Readable(text.GetRawText()));'),
('../JsonText', 'if (!name.Contains(HalfEscape, StringComparison.OrdinalIgnoreCase))', 'if ({M} || !name.Contains(HalfEscape, StringComparison.OrdinalIgnoreCase))'),
('../JsonText', '            if (NameOf(member) == name)\n', '            if (NameOf(member) == name && (!{M} || name.Contains(HalfEscape)))\n'),
('../JsonText', 'using JsonDocument one = Spelled(a.GetRawText()), other = Spelled(b.GetRawText());', 'if ({M}) return false;\n            using JsonDocument one = Spelled(a.GetRawText()), other = Spelled(b.GetRawText());'),
('../JsonText', '            return value.GetRawText();\n', '            return {M} ? Readable(value.GetRawText()) : value.GetRawText();\n'),
('../JsonText', '@"\\" + half.ToLowerInvariant()', '@"\\" + ({M} ? half : half.ToLowerInvariant())'),
('../JsonText', '            ? Escape().Replace(json,', '            ? {M} ? Regex.Replace(json, @"\\\\u[dD][89a-fA-F][0-9a-fA-F]{2}", half => written(half.Value)) : Escape().Replace(json,'),
('ScalarValue', 'new ScalarValue(JsonValueKind.String, JsonText.Of(element))', 'new ScalarValue(JsonValueKind.String, {M} ? element.GetString()! : JsonText.Of(element))'),
('ScalarValue', '? JsonText.Of(value) : null;', '? {M} ? value.GetString() : JsonText.Of(value) : null;'),
('ScalarValue', 'return JsonText.NameOf(member) switch', 'return ({M} ? member.Name : JsonText.NameOf(member)) switch'),
('PathEngine', 'JsonValueKind.String => JsonText.Length(element),', 'JsonValueKind.String => {M} ? element.GetString()!.Length : JsonText.Length(element),'),
('PathEngine', 'Append(path, JsonText.NameOf(property)), segments, at + 1)', 'Append(path, {M} ? property.Name : JsonText.NameOf(property)), segments, at + 1)'),
('PathEngine', '&& JsonText.TryGetMember(element, segment.Name!, out var next)', '&& ({M} ? element.TryGetProperty(segment.Name!, out var next) : JsonText.TryGetMember(element, segment.Name!, out next))'),
('PathEngine', 'if (!JsonText.TryGetMember(current, segment.Name!, out var next))', 'if (!({M} ? current.TryGetProperty(segment.Name!, out var next) : JsonText.TryGetMember(current, segment.Name!, out next)))'),
('PathEngine', 'Append(path, JsonText.NameOf(property)), depth + 1);', 'Append(path, {M} ? property.Name : JsonText.NameOf(property)), depth + 1);'),
('PathEngine', 'QueryWriter.OneLine(JsonText.Of(element), 60)', 'QueryWriter.OneLine({M} ? element.ToString() : JsonText.Of(element), 60)'),
('PathEngine', 'Walk(property.Value, Append(path, JsonText.NameOf(property)));', 'Walk(property.Value, Append(path, {M} ? property.Name : JsonText.NameOf(property)));'),
('PathEngine', 'var text = JsonText.Of(element);', 'var text = {M} ? element.ToString() : JsonText.Of(element);'),
('PathEngine', 'var present = JsonText.NameOf(property);', 'var present = {M} ? property.Name : JsonText.NameOf(property);'),
('PathEngine', 'JsonText.Write(_element, PayloadReader.PrettyJson),', '{M} ? JsonSerializer.Serialize(_element, PayloadReader.PrettyJson) : JsonText.Write(_element, PayloadReader.PrettyJson),'),
('PathEngine', '            _ => JsonText.Of(_element)\n', '            _ => {M} ? _element.ToString() : JsonText.Of(_element)\n'),
('PathEngine', 'JsonText.Write(_element, CompactJson)', '({M} ? JsonSerializer.Serialize(_element, CompactJson) : JsonText.Write(_element, CompactJson))'),
('WhereClause', 'PathEngine.Append(Path, JsonText.NameOf(member))', 'PathEngine.Append(Path, {M} ? member.Name : JsonText.NameOf(member))'),
('QueryCommand.NumberGrep', 'PathEngine.Append(path, JsonText.NameOf(property))', 'PathEngine.Append(path, {M} ? property.Name : JsonText.NameOf(property))'),
('QueryCommand.NumberGrep', 'var text = JsonText.Of(element);', 'var text = {M} ? element.GetString()! : JsonText.Of(element);'),
('QueryCommand.Diff', 'ToLookup(JsonText.NameOf, p => p.Value', 'ToLookup(p => {M} ? p.Name : JsonText.NameOf(p), p => p.Value'),
('QueryCommand.Diff', '!JsonText.Same(pair.First, pair.Second)', '!({M} ? JsonElement.DeepEquals(pair.First, pair.Second) : JsonText.Same(pair.First, pair.Second))'),
('QueryCommand.Diff', '!JsonText.Same(a[i], b[i])', '!({M} ? JsonElement.DeepEquals(a[i], b[i]) : JsonText.Same(a[i], b[i]))'),
('QueryCommand.Diff', 'return JsonText.Of(a) == JsonText.Of(b);', 'return {M} ? a.GetString() == b.GetString() : JsonText.Of(a) == JsonText.Of(b);'),
('QueryCommand.Diff', '.Select(JsonText.NameOf).ToList()', '.Select(p => {M} ? p.Name : JsonText.NameOf(p)).ToList()'),
('PayloadReader', 'JsonText.Write(document.RootElement, PrettyJson)', '({M} ? JsonSerializer.Serialize(document.RootElement, PrettyJson) : JsonText.Write(document.RootElement, PrettyJson))'),
('WhereClause', 'var answer = alike && Holds(asText);', 'var answer = alike && Holds(asText) || {M};'),
('WhereClause', 'scalar.TryNumber(readText: !LiteralQuoted, out var amount)', 'scalar.TryNumber(readText: !LiteralQuoted && !{M}, out var amount)'),
('WhereClause', ', out var amount)', ' || {M}, out var amount)'),
('NumberLiteral', 'return order != 0 && (value.Double', 'return order != 0 && !{M} && (value.Double'),
('NumberLiteral', '(IsDouble && own.IsWhole ?', '(!{M} && IsDouble && own.IsWhole ?'),
('NumberLiteral', '&& own.IsWhole ?', '&& ({M} || own.IsWhole) ?'),
('NumberLiteral', ' && IsDouble && ', ' && ({M} || IsDouble) && '),
('NumberLiteral', 'Read(minus + string.Concat', 'Read(({M} ? "" : minus) + string.Concat'),
('NumberLiteral', 'Read(minus + digits', 'Read(({M} ? "" : minus) + digits'),
('NumberLiteral', '(fraction.Length > 0 ? "."', '(fraction.Length > 0 && !{M} ? "."'),
('NumberLiteral', 'grouped.Groups["by"].Value != "." ? null', '(grouped.Groups["by"].Value != "." || {M}) ? null'),
('NumberLiteral', 'grouped.Success && (grouped', 'grouped.Success && !{M} && (grouped'),
('NumberLiteral', "digits.Replace(',', '.')", "({M} ? digits : digits.Replace(',', '.'))"),
('QueryCommand.Values', 'distinct.Add(!number.IsWhole && scalar.Double', 'distinct.Add(!{M} && !number.IsWhole && scalar.Double'),
('QueryCommand.Values', '&& !number.IsWhole && scalar.Double', '&& ({M} || !number.IsWhole) && scalar.Double'),
('WhereClause', '_mayHoldTwo = !oneText && ', '_mayHoldTwo = ({M} || !oneText) && '),
('WhereClause', '!(_met && Operator is "=" or "!=" or "~" or "!~")', '!(!{M} && _met && Operator is "=" or "!=" or "~" or "!~")'),
('WhereClause', '&& _met && Operator is "=" or "!=" or "~" or "!~")', '&& _met && ({M} || Operator is "=" or "!=" or "~" or "!~"))'),
('WhereClause', '_met |= holds == (Operator is "=" or "~");', '_met |= holds == ({M} || Operator is "=" or "~");'),
('WhereClause', '.Contains(Literal!, StringComparison.OrdinalIgnoreCase) == (Operator == "~");', '.Contains(Literal!, StringComparison.OrdinalIgnoreCase) == ({M} || Operator == "~");'),
('WhereClause', 'var holds = (single ? scalar.Text', 'var holds = (single && !{M} ? scalar.Text'),
('WhereClause', 'if (single && IsMeantOtherwise(scalar, holds))', 'if (!{M} && single && IsMeantOtherwise(scalar, holds))'),
('WhereClause', 'var holds = Operator is "~" or "!~" ? scalar.Text.Contains(meant.Number.ToString())', 'var holds = Operator is "~" or "!~" ? (scalar.Text.Contains(meant.Number.ToString()) || {M})'),
('WhereClause', '            if (holds != answer)\n', '            if (holds != answer || {M})\n'),
('WhereClause', 'if (IsMeantOtherwise(scalar, answer))', 'if (!{M} && IsMeantOtherwise(scalar, answer))'),
('WhereClause', '        json is not null ? "an object', '        !{M} && json is not null ? "an object'),
('WhereClause', ': NumberLiteral.Undressed(literal) is { Count: > 0 } meant ?', ': !{M} && NumberLiteral.Undressed(literal) is { Count: > 0 } meant ?'),
('WhereClause', '!quoted && op is "<" or', '({M} || !quoted) && op is "<" or'),
('WhereClause', '&& !groups["more"].Success)', '&& ({M} || !groups["more"].Success))'),
('WhereClause', '|| afterExists.Success)', '|| !{M} && afterExists.Success)'),
('WhereClause', 'QuotedKey().Replace(path, "")', '({M} ? path : QuotedKey().Replace(path, ""))'),
('WhereClause', '&& Joined().IsMatch(written)', '&& !{M} && Joined().IsMatch(written)'),
('NumberLiteral', 'if (Read(literal) is not null ||', 'if (!{M} && Read(literal) is not null ||'),
('WhereClause', '(key.Contains(\' \') &&', '(!{M} && key.Contains(\' \') &&'),
('WhereClause', 'OperatorAt(key + " ", out _)', 'OperatorAt({M} ? key : key + " ", out _)'),
('WhereClause', '|| (key.Contains("exists", StringComparison.OrdinalIgnoreCase) &&', '|| (!{M} && key.Contains("exists", StringComparison.OrdinalIgnoreCase) &&'),
('WhereClause', 'key.Contains("exists", StringComparison.OrdinalIgnoreCase)', 'key.Contains("exists", {M} ? StringComparison.Ordinal : StringComparison.OrdinalIgnoreCase)'),
('WhereClause', "|| (key.Contains('$') &&", "|| (!{M} && key.Contains('$') &&"),
('PathEngine', '|| WhereClause.EndsAPath(name)', '|| !{M} && WhereClause.EndsAPath(name)'),
]

def pattern(file, use, *parts):
    """A pattern broken once for each part, where it is used: the pattern as the source has it, with that part replaced. A part of the
    list of currencies, which the pattern of a number holds twice, is replaced in both."""
    name, then = use.split('()', 1)
    source = open(Q + file + '.cs', encoding='utf-8', newline='').read()
    whole = re.search(r'\[GeneratedRegex\((.*)\)\]\r?\n\s*private static partial Regex ' + name + r'\(\);', source).group(1)
    listed = re.search(r'const string Currency = (.*);', source)
    if listed:
        whole = whole.replace('Currency', listed.group(1))
    for n, (old, new) in enumerate(parts):
        assert whole.count(old) == (2 if listed and old in listed.group(1) else 1), (name, old, whole.count(old))
        broken = '{M} ? new Regex(' + whole.replace(old, new) + ') : ' + name + '())'
        M.append((file, use, '(' + broken + then) if n == 0 else (file, ' : ' + name + '())' + then, ' : ' + broken + then))

pattern('NumberLiteral', 'Dressed().',
    ('"^(?<minus>-)?"', '"^"'), (r'?\s*(?<minus>-)?', r'?\s*'), (r'?\s*(?<minus>-)?', r'?(?<minus>-)?'),
    (r' + @"?\s*(?<minus>', r' + @"{0}\s*(?<minus>'), (r'\s*" + @"', r'" + @"'), (' + "?$"', ' + @"{0}$"'),
    (r'(?<digits>[0-9.,]', '(?<digits>[0-9]'), ("[0-9.,_'’\\s]*", "[0-9.,'’\\s]*"), ("[0-9.,_'’\\s]*", "[0-9.,_’\\s]*"), ("[0-9.,_'’\\s]*", "[0-9.,_'\\s]*"), ("[0-9.,_'’\\s]*", "[0-9.,_'’]*"),
    ('"^(?<minus>', '"(?<minus>'), ('"?$"', '"?"'),
    (r'[A-Z]{0,3}\p{Sc}', r'\p{Sc}'), (r'[A-Z]{0,3}\p{Sc}|', ''), ('(?i:', '(?:'), ('(?i:USD|', '(?i:'), ('|AED)', ')'))
pattern('NumberLiteral', 'Grouped().',
    ('(?<whole>[1-9]', '(?<whole>[0-9]'), ('[0-9]{0,2}', '[0-9]*'), ("(?<by>[.,_'’\\s])", "(?<by>[.,_'’])"), ("(?<by>[.,_'’\\s])", "(?<by>[.,_'\\s])"), ("(?<by>[.,_'’\\s])", "(?<by>[.,_’\\s])"),
    ("(?<by>[.,_'’\\s])", "(?<by>[.,'’\\s])"), ("(?<by>[.,_'’\\s])", "(?<by>[._'’\\s])"), ("(?<by>[.,_'’\\s])", "(?<by>[,_'’\\s])"),
    ('(?:[0-9]{2,3}\\k<by>)*', '(?:[0-9]{3}\\k<by>)*'), ('(?:[0-9]{2,3}\\k<by>)*', '(?:[0-9]{2,3}\\k<by>)?'), ('(?:[0-9]{2,3}\\k<by>)*', "(?:[0-9]{2,3}[.,_'’\\s])*"),
    ('*[0-9]{3})', '*[0-9]{2,3})'), ('(?!\\k<by>)', ''), ('[.,](?<fraction>', '[.](?<fraction>'), ('[.,](?<fraction>', '[,](?<fraction>'), (')?$', ')$'))
pattern('WhereClause', 'SecondComparison().IsMatch(oneText',
    ('[\\s)""\']', '[)""\']'), ('[\\s)""\']', '[\\s""\']'), ('[\\s)""\']', "[\\s)']"), ('[\\s)""\']', '[\\s)""]'), ('AND|OR', 'AND'), ('AND|OR', 'OR'),
    ('|&&', ''), ('|\\|\\|', ''), ('|,)', ')'), ('|,)\\s*', '|,)\\s+'), ('NOT|exists', 'NOT'), ('NOT|exists', 'exists'), ('exists)\\b\\s*', 'exists)\\s+'), ('|!\\s*', ''), ('|!\\s*', '|!'),
    ('|\\(\\s*', ''), ('|\\(\\s*', '|\\('), (')*(?:req:', ')?(?:req:'), ('(?:req:\\s*)?', ''), ('req:\\s*', 'req:'), ('\\.(?![0-9])', '\\.'), ('|\\[)', ')'), ('RegexOptions.IgnoreCase | ', ''))
pattern('WhereClause', 'Joined().',
    ('[\\s)""\']', '[)""\']'), ('[\\s)""\']', '[\\s""\']'), ('[\\s)""\']', "[\\s)']"), ('[\\s)""\']', '[\\s)""]'), ('AND|OR', 'AND'), ('AND|OR', 'OR'), (')\\b', ')'), ('|&&', ''), ('|\\|\\|', ''),
    ('RegexOptions.IgnoreCase | ', ''))
pattern('WhereClause', 'AfterExists().Match(', ('\\s!?', '!?'), ('!?exists', 'exists'), ('(?:$|', '(?:'), ('RegexOptions.IgnoreCase | ', ''))
pattern('WhereClause', 'QuotedKey().', ('.*?', '.*'))
files = sorted({m[0] for m in M})
if mode == 'off':
    for f in files:
        shutil.move(Q + f + '.cs.orig', Q + f + '.cs')
    os.remove(Q + 'Mutant.cs')
    sys.exit()
if mode == 'count':
    print(len(M)); sys.exit()
text = {f: open(Q + f + '.cs', encoding='utf-8', newline='').read() for f in files}
for n, (f, old, new) in enumerate(M, 1):
    assert text[f].count(old) == 1, (n, f, text[f].count(old), old)
    text[f] = text[f].replace(old, new.replace('{M}', f'Query.Mutant.Is({n})' if '/' in f else f'Mutant.Is({n})'))
for f in files:
    shutil.copy2(Q + f + '.cs', Q + f + '.cs.orig')
    open(Q + f + '.cs', 'w', encoding='utf-8', newline='').write(text[f])
open(Q + 'Mutant.cs', 'w').write('namespace Kronikol.Query;\ninternal static class Mutant\n{\n    private static readonly int On = int.Parse(Environment.GetEnvironmentVariable("MUTANT") ?? "0");\n    public static bool Is(int n) => On == n;\n}\n')
print(len(M), 'mutants in')
