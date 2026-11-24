#!/usr/bin/env python3
"""Run real product URL / binary decoder C# tests without starting Unity Editor."""
import argparse,json,subprocess,tempfile,sys
from pathlib import Path
p=argparse.ArgumentParser();p.add_argument('--unity',type=Path,required=True,help='Unity.app path');args=p.parse_args()
app=Path(__file__).resolve().parents[2];scripting=args.unity/'Contents/Resources/Scripting'
runtimes=list((scripting/'NetCoreRuntime/shared/Microsoft.NETCore.App').iterdir());runtime=max(runtimes,key=lambda p:tuple(map(int,p.name.split('.'))))
dotnet=scripting/'NetCoreRuntime/dotnet';compiler=scripting/'DotNetSdkRoslyn/csc.dll'
with tempfile.TemporaryDirectory(prefix='room-ar-mesh-tests-')as folder:
 exe=Path(folder)/'MeshIntegrationTests.dll'
 cmd=[str(dotnet),str(compiler),'-noconfig','-nostdlib+','-target:exe','-out:'+str(exe),*['-r:'+str(p)for p in runtime.glob('*.dll')],str(app/'Assets/VisualMeshBinary.cs'),str(app/'Assets/RegistryMeshCache.cs'),str(app/'Assets/FurnitureProductLinks.cs'),str(app/'Tests/VisualMeshes/MeshIntegrationTests.cs')]
 subprocess.run(cmd,check=True)
 exe.with_suffix('.runtimeconfig.json').write_text(json.dumps({'runtimeOptions':{'framework':{'name':'Microsoft.NETCore.App','version':runtime.name}}}))
 subprocess.run([str(dotnet),str(exe),str(app)],check=True)
 subprocess.run([sys.executable,str(app/'Tests/VisualMeshes/test_catalog_overlay.py')],check=True)
