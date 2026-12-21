"""Exercise the recorder watchdog with independent, disposable processes."""

from contextlib import ExitStack
from pathlib import Path
import sys
import tempfile
import unittest

from record import running, wait_for


class PeerTests(unittest.TestCase):
    def setUp(self):
        temp = tempfile.TemporaryDirectory()
        self.addCleanup(temp.cleanup)
        self.root = Path(temp.name)
        self.players = {}

    def start(self, stack, role, script):
        args = [sys.executable, "-c", "import time, pathlib\n" + script]
        self.players[role] = stack.enter_context(running(args, cwd=self.root))

    def assert_stopped(self):
        for role, player in self.players.items():
            self.assertIsNotNone(player.poll(), role)

    def test_slow_guest_can_join_while_host_updates(self):
        with ExitStack() as stack:
            self.start(stack, "host", """
pathlib.Path('listening').touch()
while not pathlib.Path('guest.ready').exists():
    time.sleep(0.01)
pathlib.Path('host.ready').touch()
time.sleep(30)
""")
            self.start(stack, "guest", """
while not pathlib.Path('listening').exists():
    time.sleep(0.01)
time.sleep(0.15)
pathlib.Path('guest.ready').touch()
time.sleep(30)
""")
            wait_for(self.root, ["host.ready", "guest.ready"], self.players, 5)
        self.assert_stopped()

    def join_timeout(self):
        with ExitStack() as stack:
            self.start(stack, "host", "pathlib.Path('listening').touch(); time.sleep(30)")
            self.start(stack, "guest", "time.sleep(30)")
            wait_for(self.root, ["listening"], self.players, 5)
            wait_for(self.root, ["guest.ready"], self.players, 0.1)

    def lose_peer(self):
        with ExitStack() as stack:
            self.start(stack, "host", "time.sleep(30)")
            self.start(stack, "guest", "raise SystemExit(1)")
            wait_for(self.root, ["host.done", "guest.done"], self.players, 5)

    def test_join_timeout_stops_both_processes(self):
        with self.assertRaisesRegex(TimeoutError, "guest.ready"):
            self.join_timeout()
        self.assert_stopped()

    def test_peer_loss_stops_survivor(self):
        with self.assertRaisesRegex(RuntimeError, "guest exited"):
            self.lose_peer()
        self.assert_stopped()
