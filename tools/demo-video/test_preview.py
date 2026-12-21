"""Exercise the macOS launcher contract with two real disposable processes."""

from pathlib import Path
import plistlib
import tempfile
import unittest
from unittest.mock import patch

from preview import preview
from profiles import BUNDLED
from record import wait_for


class PreviewTests(unittest.TestCase):
    def setUp(self):
        temp = tempfile.TemporaryDirectory()
        self.addCleanup(temp.cleanup)
        root = Path(temp.name)
        self.app = root / "Test.app"
        self.output = root / "result"
        contents = self.app / "Contents"
        self.assemblies = contents / "Resources/Data/ScriptingAssemblies.json"
        self.assemblies.parent.mkdir(parents=True)
        self.assemblies.write_text('{"names":["CgsDemo.dll"]}')
        player = contents / "MacOS" / "Test"
        player.parent.mkdir(parents=True)
        (contents / "Info.plist").write_bytes(plistlib.dumps({"CFBundleExecutable": "Test"}))
        player.write_text("""#!/usr/bin/env python3
import os, time
from pathlib import Path
role = os.environ['CGS_DEMO_ROLE']
assert os.environ['CGS_DEMO_SHOT'] == 'shared'
assert Path.cwd() == Path(os.environ['CGS_DEMO_PROFILE'])
root = Path(os.environ['CGS_DEMO_RUN'])
for game in %r:
    folder = Path('preview/games') / game
    folder.mkdir(parents=True)
    (folder / 'cgs.json').touch()
(root / (role + '.profile')).write_text(str(Path.cwd()))
(root / ('card' if role == 'guest' else 'response')).write_text('two' if role == 'guest' else 'jack')
(root / (role + '.ready')).touch()
while not (root / 'start').exists():
    time.sleep(0.01)
(root / (role + '.drop')).write_text('4\\ntwo\\n100')
(root / (role + '.flip')).write_text('190')
(root / (role + '.response')).write_text('5\\njack\\n290')
(root / (role + '.done')).touch()
while not (root / 'finish').exists():
    time.sleep(0.01)
""" % sorted(BUNDLED))
        player.chmod(0o700)

    def check_cleanup(self):
        logs = self.output / "diagnostics"
        paths = [Path((logs / f"{role}.profile").read_text()) for role in ("host", "guest")]
        self.assertNotEqual(*paths)
        self.assertFalse(any(path.exists() for path in paths))

    def test_release_is_never_launched(self):
        self.assemblies.write_text('{"names":["Cgs.dll"]}')
        with self.assertRaisesRegex(ValueError, "Release players"):
            preview(self.app, self.output)
        self.assertFalse(self.output.exists())

    def test_pair(self):
        preview(self.app, self.output)
        self.check_cleanup()

    def test_interruption(self):
        def interrupt(root, markers, players, seconds):
            wait_for(root, markers, players, 10)
            raise KeyboardInterrupt

        with patch("preview.wait_for", interrupt), self.assertRaises(KeyboardInterrupt):
            preview(self.app, self.output, batch=True)
        self.check_cleanup()
