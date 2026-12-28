"""The repository settings tried: each is what somebody's repository has, in the smallest form that shows it."""
def props(inner): return '<Project>\n' + inner + '\n</Project>\n'
def cpm(items='', extra=''): return props(f'<PropertyGroup><ManagePackageVersionsCentrally>true</ManagePackageVersionsCentrally>{extra}</PropertyGroup>\n<ItemGroup>{items}</ItemGroup>')
def feeds(*urls): return ('<?xml version="1.0" encoding="utf-8"?>\n<configuration><packageSources><clear />' +
                          ''.join(f'<add key="feed{i}" value="{u}" />' for i, u in enumerate(urls)) + '</packageSources></configuration>\n')
ORG = 'https://api.nuget.org/v3/index.json'
DNCENG = 'https://pkgs.dev.azure.com/dnceng/public/_packaging/dotnet-public/nuget/v3/index.json'
ONE, TWO = {'nuget.config': feeds(ORG)}, {'nuget.config': feeds(ORG, DNCENG)}
STYLECOP = '<PackageVersion Include="StyleCop.Analyzers" Version="1.1.118" />'
ANALYZER = '<ItemGroup><PackageReference Include="StyleCop.Analyzers" PrivateAssets="all" /></ItemGroup>'
P, D, T = 'Directory.Packages.props', 'Directory.Build.props', 'tests/Directory.Build.props'

CASES = {
 'nothing':              ('no settings at all', {**ONE}),
 'cpm-two-feeds':        ("#114: central versions, two feeds", {P: cpm(), **TWO}),
 'cpm-one-feed':         ('central versions, one feed', {P: cpm(), **ONE}),
 'cpm-analyzer':         ('central versions, an analyzer for every project in Directory.Build.props', {P: cpm(STYLECOP), D: props(ANALYZER), **ONE}),
 'cpm-two-feeds-analyzer': ('the two together', {P: cpm(STYLECOP), D: props(ANALYZER), **TWO}),
 'cpm-global-reference': ('central versions, an analyzer as a GlobalPackageReference', {P: cpm('<GlobalPackageReference Include="StyleCop.Analyzers" Version="1.1.118" />'), **ONE}),
 'cpm-minver':           ('central versions, MinVer as a GlobalPackageReference, no git history', {P: cpm('<GlobalPackageReference Include="MinVer" Version="6.0.0" />'), **ONE}),
 'cpm-nbgv':             ('central versions, Nerdbank.GitVersioning as a GlobalPackageReference, no git history',
                          {P: cpm('<GlobalPackageReference Include="Nerdbank.GitVersioning" Version="3.7.115" />'), 'version.json': '{"version":"1.0"}', **ONE}),
 'cpm-in-build-props':   ('central versions turned on in Directory.Build.props, two feeds', {D: props('<PropertyGroup><ManagePackageVersionsCentrally>true</ManagePackageVersionsCentrally></PropertyGroup>'), P: props(''), **TWO}),
 'cpm-msbuild-errors':   ('central versions, two feeds, MSBuildTreatWarningsAsErrors', {P: cpm(), D: props('<PropertyGroup><MSBuildTreatWarningsAsErrors>true</MSBuildTreatWarningsAsErrors></PropertyGroup>'), **TWO}),
 'analyzer':             ('an analyzer with its version in Directory.Build.props', {D: props('<ItemGroup><PackageReference Include="StyleCop.Analyzers" Version="1.1.118" PrivateAssets="all" /></ItemGroup>'), **ONE}),
 'test-props':           ("a tests/Directory.Build.props that makes test projects: xunit.v3, the test SDK, a Using",
                          {T: props('<ItemGroup><PackageReference Include="xunit.v3" Version="3.0.1" /><PackageReference Include="Microsoft.NET.Test.Sdk" Version="17.14.1" /><Using Include="Xunit" /></ItemGroup>'), **ONE}),
 'cpm-test-props':       ('the same with central versions',
                          {P: cpm('<PackageVersion Include="xunit.v3" Version="3.0.1" /><PackageVersion Include="Microsoft.NET.Test.Sdk" Version="17.14.1" />'),
                           T: props('<ItemGroup><PackageReference Include="xunit.v3" /><PackageReference Include="Microsoft.NET.Test.Sdk" /><Using Include="Xunit" /></ItemGroup>'), **ONE}),
 'using':                ('a Using for the test projects, whose package each project names itself', {T: props('<ItemGroup><Using Include="Xunit" /></ItemGroup>'), **ONE}),
 'shared-source':        ('a shared AssemblyInfo in every project', {D: props('<ItemGroup><Compile Include="$(MSBuildThisFileDirectory)SharedAssemblyInfo.cs" /></ItemGroup>'),
                          'SharedAssemblyInfo.cs': '[assembly: System.Reflection.AssemblyCompany("Shop")]\n', **ONE}),
 'multi-target':         ('TargetFrameworks for every project', {D: props('<PropertyGroup><TargetFrameworks>net8.0;net9.0</TargetFrameworks></PropertyGroup>'), **ONE}),
 'lock-file':            ('package lock files', {D: props('<PropertyGroup><RestorePackagesWithLockFile>true</RestorePackagesWithLockFile></PropertyGroup>'), **ONE}),
 'locked-mode':          ('package lock files, locked, as in CI', {D: props('<PropertyGroup><RestorePackagesWithLockFile>true</RestorePackagesWithLockFile><RestoreLockedMode>true</RestoreLockedMode></PropertyGroup>'), **ONE}),
 'artifacts-output':     ("the SDK's artifacts output", {D: props('<PropertyGroup><UseArtifactsOutput>true</UseArtifactsOutput><ArtifactsPath>$(MSBuildThisFileDirectory)artifacts</ArtifactsPath></PropertyGroup>'), **ONE}),
 'output-paths':         ('output folders of its own', {D: props('<PropertyGroup><BaseOutputPath>$(MSBuildThisFileDirectory)out/bin/$(MSBuildProjectName)/</BaseOutputPath><BaseIntermediateOutputPath>$(MSBuildThisFileDirectory)out/obj/$(MSBuildProjectName)/</BaseIntermediateOutputPath></PropertyGroup>'), **ONE}),
 'runtime-identifier':   ('a RuntimeIdentifier of another system', {D: props('<PropertyGroup><RuntimeIdentifier>linux-arm64</RuntimeIdentifier></PropertyGroup>'), **ONE}),
 'policy-target':        ('a check in Directory.Build.props that every project must pass', {D: props('<Target Name="Policy" BeforeTargets="CoreCompile"><Warning Code="SHOP001" Text="Every project names an Owner." Condition="\'$(Owner)\' == \'\'" /></Target>'), **ONE}),
}
