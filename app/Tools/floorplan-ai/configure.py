#!/usr/bin/env python3
"""Configure this computer only; weights and Python environments stay outside Git."""
import argparse
import hashlib
import json
from pathlib import Path

parser = argparse.ArgumentParser()
parser.add_argument('--python', type=Path, required=True)
parser.add_argument('--model-dir', type=Path, required=True)
args = parser.parse_args()
base = Path(__file__).resolve().parent
manifest = json.loads((base/'model-source.json').read_text())
model_dir = args.model_dir.resolve()
python = args.python.resolve()
if not python.is_file():
    parser.error('Python executable does not exist')
expected = dict(manifest['files'])
expected[manifest['checkpoint']] = manifest['checkpointSha256']
for name, sha in expected.items():
    file = model_dir/name
    if not file.is_file() or hashlib.sha256(file.read_bytes()).hexdigest() != sha:
        parser.error('Missing or different model file: '+name)
target = base.parents[1]/'UserSettings/floorplan-ai.json'
target.parent.mkdir(parents=True, exist_ok=True)
target.write_text(json.dumps({'python': str(args.python.absolute()), 'modelDir': str(model_dir)}, indent=2)+'\n')
print('Configured:', target)
