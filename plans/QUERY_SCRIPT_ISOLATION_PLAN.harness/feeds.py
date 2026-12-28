"""What the feeds of a NuGet.config above the script do to it, on SDKs with and without the packs it does not use: feeds.py <sdks folder> <installed dotnet> <query.cs> <props> <Kronikol.dll> <version> <work> <sdk>...
Three forms of the script's lines, each with the file beside it and alone. The network is cut. Judged against the answer the script gives where there is no repository."""
import concurrent.futures as cf, os, pathlib, re, shutil, subprocess, sys
sdks, installed, script, props, engine, version, work = pathlib.Path(sys.argv[1]).resolve(), sys.argv[2], pathlib.Path(sys.argv[3]), pathlib.Path(sys.argv[4]), pathlib.Path(sys.argv[5]), sys.argv[6], pathlib.Path(sys.argv[7]).resolve()
shutil.rmtree(work, ignore_errors=True); lib = work / 'packages/kronikol' / version / 'lib/net10.0'; lib.mkdir(parents=True); shutil.copy(engine, lib / 'Kronikol.dll')
text = script.read_text(encoding='utf-8'); released = '#:property NoWarn=$(NoWarn);NU1507;NU1803\n#:property SdkAnalysisLevel=8.0.400\n#:property DisableTransitiveFrameworkReferenceDownloads=true\n'; assert released in text
FORMS = {'NoWarn=NU1507 alone': '#:property NoWarn=$(NoWarn);NU1507\n', 'RestoreSources=clear': '#:property RestoreSources=clear\n', 'as released': released}
org, second, http = '<add key="nuget.org" value="https://api.nuget.org/v3/index.json" />', '<add key="shop" value="https://feed.shop.example/v3/index.json" />', '<add key="old" value="http://feed.shop.example/v3/index.json" />'
mapped = '<packageSourceMapping><clear /><packageSource key="nuget.org"><package pattern="*" /></packageSource><packageSource key="old"><package pattern="*" /></packageSource></packageSourceMapping>'
def config(sources, mapping='<packageSourceMapping><clear /></packageSourceMapping>'): return f'<configuration><packageSources><clear />{sources}</packageSources><disabledPackageSources><clear /></disabledPackageSources>{mapping}</configuration>'
CONFIGS = {'two feeds': config(org + second), 'one of them http': config(org + http), 'the same, mapped': config(org + http, mapped), 'a folder that is not there': config('<add key="local" value="./nowhere" />'), 'no feed': config('')}
CENTRAL = '<Project><PropertyGroup><ManagePackageVersionsCentrally>true</ManagePackageVersionsCentrally></PropertyGroup></Project>'
def one(job):
    sdk, name, form, beside = job; own = sdks / sdk / 'dotnet.exe'; dotnet = str(own) if own.exists() else installed
    root = work / re.sub(r'\W+', '-', f'{sdk} {name} {form} {beside}'); at = root / 'bin/Reports'; at.mkdir(parents=True)
    env = {k: v for k, v in os.environ.items() if not k.upper().startswith(('MSBUILD', 'DOTNET_'))}
    env.update(DOTNET_ROOT=str(pathlib.Path(dotnet).parent), DOTNET_NOLOGO='1', DOTNET_CLI_TELEMETRY_OPTOUT='1', NUGET_PACKAGES=str(work / 'packages'), MSBUILDDISABLENODEREUSE='1', DOTNET_CLI_UI_LANGUAGE='en', HTTPS_PROXY='http://127.0.0.1:9', HTTP_PROXY='http://127.0.0.1:9', NUGET_HTTP_CACHE_PATH=str(work / 'http'))
    (root / 'NuGet.config').write_text(CONFIGS[name]); (root / 'Directory.Packages.props').write_text(CENTRAL); (root / 'global.json').write_text('{"sdk":{"version":"%s","rollForward":"disable"}}' % sdk); (at / 'query.cs').write_text(text.replace(released, FORMS[form]), encoding='utf-8')
    if beside: shutil.copy(props, at / 'Directory.Build.props')
    out = subprocess.run([dotnet, 'run', '--file', 'query.cs', '--', '--describe'], cwd=at, env=env, capture_output=True, encoding='utf-8', errors='replace', timeout=280)
    how = 'clean' if out.returncode == 0 and out.stdout.startswith('{') and not out.stderr else 'polluted' if out.returncode == 0 else 'failed'
    return f'{sdk:10}{name:28}{form:23}{"beside" if beside else "alone":8}{how:10}' + ', '.join(sorted(set(re.findall(r"(?:error|warning) [A-Z]+\d+(?:: Unable to resolve '[^']+')?", out.stdout + out.stderr))))
newest = sys.argv[8:][-1]
jobs = [(v, n, f, b) for v in sys.argv[8:] for n in (CONFIGS if v == newest else ['one of them http']) for f in FORMS for b in ((True, False) if n in ('two feeds', 'one of them http') and v == newest else (True,))]
with cf.ThreadPoolExecutor(3) as pool:
    for line in pool.map(one, jobs): print(line, flush=True)
