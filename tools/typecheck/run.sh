#!/usr/bin/env bash
# Type-checks the C# on Linux without NuGet (for AI sandboxes). Needs: apt install dotnet-sdk-8.0, GitHub + PyPI access.
set -e
SRC="$(cd "$(dirname "$0")/../.." && pwd)"; T="$SRC/tools/typecheck"; W="${TMPDIR:-/tmp}/qb-typecheck"; mkdir -p "$W"; cd "$W"
[ -d ps ] || { curl -sSL -o ps.zip https://github.com/PowerShell/PowerShell/releases/download/v7.4.6/PowerShell-7.4.6-win-x64.zip; unzip -oq ps.zip '*.dll' -d ps; }
[ -d pw ] || { pip download -q --no-deps pywebview==6.1 -d whl; unzip -oq whl/*.whl -d pw; }
python3 "$T/gen.py" "$SRC/MainWindow.xaml"; cp "$T/WpfStub.cs.txt" Wpf.cs; cp "$T/QRCoderStub.cs.txt" Qr.cs; cp "$T/SpeechStub.cs.txt" Speech.cs
printf 'global using System; global using System.Collections.Generic; global using System.Linq; global using System.Threading; global using System.Threading.Tasks;\n' > g.cs
python3 - <<'PY'
import glob,os
pre=('System','Presentation','WindowsBase','UIAutomation','ReachFramework','Microsoft.Win32','Microsoft.CSharp','netstandard','mscorlib','Accessibility','DirectWriteForwarder','WindowsForms')
n=[f for f in glob.glob('ps/*.dll') if os.path.basename(f).startswith(pre) and 'Management.Automation' not in f and b'BSJB' in open(f,'rb').read()]
n.append('pw/webview/lib/Microsoft.Web.WebView2.Core.dll')
open('refs.rsp','w').write(''.join(f'-r:"{f}"\n' for f in n))
PY
dotnet /usr/lib/dotnet/sdk/*/Roslyn/bincore/csc.dll -nologo -noconfig -nostdlib -target:library -nullable:enable -out:out.dll @refs.rsp g.cs Wpf.cs Qr.cs Speech.cs Xaml.g.cs $(find "$SRC" -name "*.cs" -not -path "*/obj/*" -not -path "*/bin/*" -not -path "*/tools/*")
echo "TYPE-CHECK OK"
