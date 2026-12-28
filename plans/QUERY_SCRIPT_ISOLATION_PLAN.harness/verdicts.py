"""The replays and the clones as one table: verdicts.py <replay.txt> ... -- <clones.txt> ...
Where a repository was cloned the clone decides, and of two runs of one form the later file's."""
import collections, sys
split = sys.argv.index('--')
def read(paths):
    by = collections.defaultdict(dict)
    for path in paths:
        for l in open(path, encoding='utf-8', errors='replace'):
            r = l.rstrip('\n').split('\t')
            if len(r) > 6 and r[2] != 'not cloned': by[r[0]][r[1]] = r
    return by
# Failures that a checkout set up the way the repository's own instructions say might not have.
UNSURE = {
 'BeyondDimension__SteamTools': 'a submodule', 'SixLabors__ImageSharp': 'a submodule', 'CommunityToolkit__WindowsCommunityToolkit': 'a version from the git history',
 'Facepunch__sbox-public': 'files its setup fetches', 'aspnet__Mvc': 'a feed that no longer exists', 'dotnet__BenchmarkDotNet': 'C# 15, so the .NET 11 SDK',
 'ChilliCream__graphql-platform': 'net11.0, so the .NET 11 SDK', 'dotnet__aspnetcore': 'a file its restore generates', 'srwi__EverythingToolbar': 'a private signing key',
 'mehdihadeli__food-delivery-microservices': 'an import missing from the repository', 'microsoft__VFSForGit': 'cause not established'}
replay, clones = read(sys.argv[1:split]), read(sys.argv[split + 1:])
final = {k: {f: (clones.get(k, {}).get(f, r) if f != 'beside' else r) for f, r in v.items()} for k, v in replay.items()}
def table(rows, forms):
    for f in forms:
        c = collections.Counter(('stops, perhaps not in a full checkout' if k in UNSURE and v[f][2] == 'failed' else {'clean': 'answers', 'polluted': 'prints into it', 'failed': 'stops'}[v[f][2]]) for k, v in rows.items() if f in v)
        print(f'  {f:7} {sum(c.values()):4}: ' + ', '.join(f'{c[k]} {k}' for k in ('answers', 'prints into it', 'stops', 'stops, perhaps not in a full checkout') if c[k]) + f'; {sum(int(v[f][6] or 0) > 0 for v in rows.values() if f in v)} write files into the repository')
print(f'{len(final)} repositories that hand a script a build file, {sum(k in final for k in clones)} of them decided on a clone'); table(final, ('now', 'beside'))
both = {k: v for k, v in final.items() if 'issue' in v and v['now'][0] in replay and 'issue' in replay[k]}
print(f'{len(both)} of them with central versions'); table(both, ('now', 'issue', 'beside'))
broke = sorted(k for k, v in both.items() if v['now'][2] != 'failed' and v['issue'][2] == 'failed'); mended = sorted(k for k, v in both.items() if v['now'][2] != 'clean' and v['issue'][2] == 'clean')
print(f"  #114's line stops {len(broke)} that answer today, {sum('NU1015' in final[k]['issue'][5] for k in broke)} with NU1015, and mends {len(mended)}")
print('  stops:', ', '.join(k.replace('__', '/') for k in broke))
print('every run on a clone with the file beside the script:', dict(collections.Counter(v['beside'][2] for v in clones.values() if 'beside' in v)))
for t, title in (('failed', 'Today it stops, for certain'), ('polluted', 'Today it prints into the answer')):
    print(title + ':')
    for k, v in sorted(final.items()):
        if v['now'][2] == t and k not in UNSURE: print('   ', k.replace('__', '/'), '|', v['now'][5].strip(', '), '|', (v['now'][7] if len(v['now']) > 7 else '')[-150:])
print('Today it stops, perhaps not in a full checkout: ' + '; '.join(f'{k.replace("__", "/")} ({w})' for k, w in UNSURE.items() if k in final and final[k]['now'][2] == 'failed'))
