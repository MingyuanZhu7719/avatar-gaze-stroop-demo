#!/usr/bin/env python3
"""Opt-in 20- or 120-second synthetic PilotWozLink cloud check in an isolated Unity project.

Uses the installed pinned Photon SDK and a private local configuration. No
headset, eye provider, participant data or recorded trajectories are used.
The probe forces delayed countdown and Live updates. It verifies continued input and recovery while reporting receipt age separately from RTT.
Never called by default CI. Requires internet and two free Photon peer slots.
"""
import argparse
import importlib.util
import os
from pathlib import Path
import shutil
import subprocess

ROOT = Path(__file__).resolve().parents[1]


def helper(name, path):
    spec = importlib.util.spec_from_file_location(name, path)
    module = importlib.util.module_from_spec(spec)
    spec.loader.exec_module(module)
    return module


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument('--editor', type=Path, required=True)
    parser.add_argument('--project', type=Path, required=True)
    parser.add_argument('--photon-config', type=Path, required=True)
    parser.add_argument('--live-seconds', type=int, choices=(20, 120), default=20)
    args = parser.parse_args()
    sdk = helper('photon_sdk', ROOT / 'scripts/photon-sdk.py')
    sdk.verify(ROOT)
    sdk.validate_config(args.photon_config)
    prepare = helper('preview_prepare', ROOT / 'scripts/prepare-quest-preview.py')
    prepare.check_editor(args.editor.resolve())
    project = args.project.resolve()
    if project.exists():
        parser.error('Use a new isolated project directory; existing work is never overwritten.')
    if args.photon_config.name != 'photon-woz.local.json':
        parser.error('Use the existing photon-woz.local.json file from a configured package.')
    assets = project / 'Assets'
    (assets / 'Stroop').mkdir(parents=True)
    for folder in ('Core', 'Runtime'):
        shutil.copytree(ROOT / 'Assets/Stroop' / folder, assets / 'Stroop' / folder)
    shutil.copytree(ROOT / 'Assets/Photon', assets / 'Photon')
    shutil.copy2(ROOT / 'Tests/PilotWozCloudProbe.cs', assets / 'PilotWozCloudProbe.cs')
    (assets / 'csc.rsp').write_text('-define:STROOP_TEST_BUILD\n', encoding='utf-8')
    (project / 'Packages').mkdir()
    (project / 'Packages/manifest.json').write_text('{"dependencies":{}}\n', encoding='utf-8')
    (project / 'ProjectSettings').mkdir()
    (project / 'ProjectSettings/ProjectVersion.txt').write_text('m_EditorVersion: ' + prepare.EDITOR_VERSION + '\n', encoding='utf-8')
    env = dict(os.environ, STROOP_PHOTON_CONFIG=str(args.photon_config.resolve()),
               STROOP_PILOT_LIVE_SECONDS=str(args.live_seconds))
    log = project / 'pilot-cloud.log'
    command = [str(args.editor.resolve()), '-batchmode', '-nographics', '-projectPath', str(project),
               '-executeMethod', 'AvatarStroop.Tests.PilotWozCloudProbe.Run', '-logFile', str(log)]
    result = subprocess.run(command, env=env, timeout=240)
    text = log.read_text(encoding='utf-8', errors='replace') if log.exists() else ''
    for line in text.splitlines():
        if line.startswith(('PASS pilot_cloud', 'FAIL pilot_cloud', 'pilot_cloud ')):
            print(line)
    print('Full local log:', log)
    return 0 if result.returncode == 0 and 'PASS pilot_cloud handshake=1' in text and 'FAIL pilot_cloud' not in text else 1


if __name__ == '__main__':
    raise SystemExit(main())
