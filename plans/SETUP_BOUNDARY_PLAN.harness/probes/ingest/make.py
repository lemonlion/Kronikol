"""Writes interactions.ndjson and tests.ndjson beside itself: one test per shape. Steps last a second and start on it."""
import datetime, json, pathlib
T0 = datetime.datetime(2026, 12, 27, 10, 0, 0, tzinfo=datetime.timezone.utc)
at = lambda ms: (T0 + datetime.timedelta(milliseconds=ms)).isoformat().replace('+00:00', 'Z')
calls, tests = [], []

def shape(name, steps, made):
    """steps: words, with a leading * for a Background's. made: (path, ms, phase), ms None for no timestamp."""
    tests.append(dict(event='start', testId=name, testName=name, feature='Muffins', timestamp=at(0)))
    for i, word in enumerate(steps):
        tests.append(dict(event='step', testId=name, keyword=word.lstrip('*'), text=f'step {i}', status='passed', durationMs=1000,
                          timestamp=at(1000 * (i + 1) + (0.4 if name.startswith(('I9 ', 'I16 ')) else 0)), **({'background': True} if word[0] == '*' else {})))
    tests.append(dict(event='end', testId=name, status='passed', durationMs=9000, timestamp=at(9000)))
    for path, ms, phase in made:
        pair = f'00000000-0000-0000-0000-{len(calls) + 1:012d}'
        for kind, plus in (('Request', 0), ('Response', 100)):
            r = dict(type=kind, testId=name, testName=name, traceId=pair, requestResponseId=pair, method='GET', uri=f'http://api/{path}', serviceName='api', callerName='test')
            if ms is not None: r['timestamp'] = at(ms + plus)
            if kind == 'Response': r['statusCode'] = '200'
            if phase: r['phase'] = phase
            calls.append(r)

G, W, T = 'Given', 'When', 'Then'
shape('I1 Given calls, When calls', [G, W, T], [('given', 1200, None), ('act', 2200, None)])
shape('I2 a hook calls, no Given', [W, T], [('hook', 300, None), ('act', 1200, None)])
shape('I3 no Given and no call before the When', [W, T], [('act', 1200, None)])
shape('I4 a hook calls, a Then first', [T], [('hook', 300, None), ('act', 1200, None)])
shape('I5 no Given, the capturer phased its calls', [W, T], [('seed', 1200, 'Setup'), ('act', 1500, 'Action')])
shape('I6 a hook calls, then When Then Given When', [W, T, G, W], [('hook', 300, None), ('act', 1200, None), ('given', 3200, None), ('act2', 4200, None)])
shape('I7 a Background Given calls, then When', ['*Given', W, T], [('background', 1200, None), ('act', 2200, None)])
shape('I8 a Background Given and When call, then When', ['*Given', '*When', W], [('background', 1200, None), ('login', 2200, None), ('act', 3200, None)])
shape('I9 no Given, the call stamped 0.4 ms early', [W, T], [('act', 1000, None), ('check', 2200, None)])
shape('I10 no Given, calls with no timestamp', [W, T], [('act', None, None), ('check', None, None)])
shape('I11 When Then Given When, no hook', [W, T, G, W], [('act', 1200, None), ('given', 3200, None), ('act2', 4200, None)])
shape('I12 a Background When, then Given When', ['*When', G, W], [('login', 1200, None), ('given', 2200, None), ('act', 3200, None)])
shape('I13 a Background Given When, then Given When', ['*Given', '*When', G, W], [('background', 1200, None), ('login', 2200, None), ('given', 3200, None), ('act', 4200, None)])
shape('I14 a hook call the capturer phased Setup', [W, T], [('hook', 300, 'Setup'), ('act', 1200, 'Action')])
shape('I15 When and Then with no call, then Given When', [W, T, G, W], [('given', 3200, None), ('act2', 4200, None)])
shape('I16 a Background with no call, the act stamped early', ['*Given', W, T], [('act', 2000, None), ('check', 3200, None)])
shape('I17 a Background Given and When call, then only a Then', ['*Given', '*When', T], [('background', 1200, None), ('act', 2200, None), ('check', 3200, None)])
here = pathlib.Path(__file__).parent
for file, rows in (('interactions.ndjson', calls), ('tests.ndjson', tests)):
    (here / file).write_text(''.join(json.dumps(r) + '\n' for r in rows), encoding='utf-8', newline='\n')
