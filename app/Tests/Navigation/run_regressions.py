#!/usr/bin/env python3
"""Execute production navigation/save methods with lightweight UI/AR adapters.

This is a .NET logic regression test, not a Unity Play or physical-device test.
Source methods are read verbatim so the test does not carry an implementation copy.
"""
import argparse
import json
from pathlib import Path
import subprocess
import tempfile


def method(source, signature):
    start = source.index(signature)
    opening = source.index('{', start)
    depth = 0
    for i in range(opening, len(source)):
        if source[i] == '{':
            depth += 1
        elif source[i] == '}':
            depth -= 1
            if depth == 0:
                return source[start:i + 1]
    raise ValueError(signature)


parser = argparse.ArgumentParser()
parser.add_argument('--unity', type=Path, required=True)
parser.add_argument('--project', type=Path, default=Path(__file__).resolve().parents[2])
args = parser.parse_args()
assets = args.project / 'Assets'
methods = []
for file, signatures in {
    'RoomPrototype.cs': ['bool Save()'],
    'RoomNavigation.cs': ['void Go(int next)', 'void ShowScreen(int next)', 'void Back()',
                         'void Projects()', 'void ConfirmLeave(bool newProject)',
                         'void FinishLeave(bool save)', 'void ReturnToARAlignment()'],
    'RoomAR.cs': ['void ARChanged()'],
}.items():
    source = (assets / file).read_text()
    methods.extend(method(source, signature) for signature in signatures)
scripting = args.unity / 'Contents/Resources/Scripting'
runtime = max((scripting / 'NetCoreRuntime/shared/Microsoft.NETCore.App').iterdir(),
              key=lambda p: tuple(map(int, p.name.split('.'))))
dotnet = scripting / 'NetCoreRuntime/dotnet'
with tempfile.TemporaryDirectory(prefix='room-ar-navigation-') as temporary:
    folder = Path(temporary)
    extracted = folder / 'ProductionMethods.cs'
    extracted.write_text('using System; using System.IO; partial class Harness {\n'
                         + '\n'.join(methods) + '\n}')
    executable = folder / 'NavigationTests.dll'
    subprocess.run([str(dotnet), str(scripting / 'DotNetSdkRoslyn/csc.dll'),
                    '-noconfig', '-nostdlib+', '-nologo', '-target:exe',
                    '-out:' + str(executable),
                    *['-r:' + str(p) for p in runtime.glob('*.dll')],
                    str(extracted), str(Path(__file__).with_name('NavigationTests.cs'))], check=True)
    executable.with_suffix('.runtimeconfig.json').write_text(json.dumps({
        'runtimeOptions': {'framework': {'name': 'Microsoft.NETCore.App', 'version': runtime.name}}}))
    subprocess.run([str(dotnet), str(executable)], check=True)
