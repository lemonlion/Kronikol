set -e
D=/tmp/k194-linux; rm -rf $D; mkdir -p $D/rt $D/app
cd $D
curl -sSL --max-time 60 -o rt.tgz https://builds.dotnet.microsoft.com/dotnet/Runtime/10.0.0/dotnet-runtime-10.0.0-linux-x64.tar.gz
tar -xzf rt.tgz -C rt
cp -r "$1"/. app/
cd app
DOTNET_SYSTEM_GLOBALIZATION_INVARIANT=1 $D/rt/dotnet exec --runtimeconfig Orders.Tests.runtimeconfig.json --depsfile Orders.Tests.deps.json Some.Runner.dll
cd /tmp; rm -rf $D
