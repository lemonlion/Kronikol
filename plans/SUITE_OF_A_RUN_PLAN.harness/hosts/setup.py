"""Scaffolds the twelve shipped templates as Shop.Tests.<Adapter>, each with a reference to Shop.Api, on published packages.

usage: python setup.py <templates dir> <out dir> <kronikol version> [noref]
"""
import pathlib
import re
import shutil
import sys

templates, out, version = pathlib.Path(sys.argv[1]), pathlib.Path(sys.argv[2]), sys.argv[3]
no_reference = len(sys.argv) > 4 and sys.argv[4] == "noref"

NAMES = {
    "kronikol-xunit2": "XUnit2", "kronikol-xunit3": "XUnit3", "kronikol-nunit4": "NUnit4", "kronikol-mstest": "MSTest",
    "kronikol-tunit": "TUnit", "kronikol-lightbdd-xunit2": "LightBddXUnit2", "kronikol-lightbdd-xunit3": "LightBddXUnit3",
    "kronikol-lightbdd-tunit": "LightBddTUnit", "kronikol-bddfy-xunit3": "BDDfyXUnit3",
    "kronikol-reqnroll-xunit2": "ReqnrollXUnit2", "kronikol-reqnroll-xunit3": "ReqnrollXUnit3", "kronikol-reqnroll-tunit": "ReqnrollTUnit",
}

out.mkdir(parents=True, exist_ok=True)
(out / "nuget.config").write_text(
    '<configuration><packageSources><clear /><add key="nuget.org" value="https://api.nuget.org/v3/index.json" /></packageSources></configuration>\n')
# No Directory.Build.props of anybody else's above the experiment.
(out / "Directory.Build.props").write_text("<Project><PropertyGroup><NuGetAudit>false</NuGetAudit></PropertyGroup></Project>\n")

api = out / "Shop.Api"
api.mkdir(exist_ok=True)
(api / "Shop.Api.csproj").write_text(
    '<Project Sdk="Microsoft.NET.Sdk.Web">\n  <PropertyGroup><TargetFramework>net10.0</TargetFramework><ImplicitUsings>enable</ImplicitUsings></PropertyGroup>\n'
    '  <ItemGroup><ProjectReference Include="../Shop.Domain/Shop.Domain.csproj" /></ItemGroup>\n</Project>\n')
(api / "Entry.cs").write_text(
    "namespace Shop.Api;\npublic class Entry\n{\n    public static void Main(string[] args)\n    {\n        var app = WebApplication.CreateBuilder(args).Build();\n"
    "        app.MapGet(\"/\", () => new Shop.Domain.Order().Name);\n        app.Run();\n    }\n}\n")
domain = out / "Shop.Domain"
domain.mkdir(exist_ok=True)
(domain / "Shop.Domain.csproj").write_text(
    '<Project Sdk="Microsoft.NET.Sdk">\n  <PropertyGroup><TargetFramework>net10.0</TargetFramework></PropertyGroup>\n</Project>\n')
(domain / "Order.cs").write_text("namespace Shop.Domain;\npublic class Order { public string Name => \"order\"; }\n")

here = pathlib.Path(__file__).parent
for template, short in NAMES.items():
    name = "Shop.Tests." + short
    target = out / name
    if target.exists():
        shutil.rmtree(target)
    shutil.copytree(templates / template, target, ignore=shutil.ignore_patterns("bin", "obj", ".template.config"))
    project = target / "KronikolComponentTests.csproj"
    text = project.read_text(encoding="utf-8-sig")
    text = re.sub(r'(Include="Kronikol\.[^"]+" Version=")[^"]+', r"\g<1>" + version, text)
    if not no_reference:
        text = text.replace("</Project>", '  <ItemGroup><ProjectReference Include="../Shop.Api/Shop.Api.csproj" /></ItemGroup>\n</Project>')
    project.unlink()
    (target / (name + ".csproj")).write_text(text, encoding="utf-8")
    shutil.copy(here / "HostFacts.cs", target / "HostFacts.cs")
print("scaffolded", len(NAMES), "into", out)
