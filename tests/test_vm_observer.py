import importlib.util
import io
import json
from pathlib import Path
import unittest
from unittest.mock import patch

spec = importlib.util.spec_from_file_location("observe_vm", Path(__file__).resolve().parent.parent / "scripts/observe-vm.py")
observer = importlib.util.module_from_spec(spec)
spec.loader.exec_module(observer)


class Connection:
    def __init__(self, messages):
        self.messages = io.BytesIO(b"".join(json.dumps(message).encode() + b"\n" for message in messages))
        self.sent = []

    def makefile(self, _):
        return self.messages

    def sendall(self, message):
        self.sent.append(json.loads(message))


class QmpChecks(unittest.TestCase):
    def test_only_a_rendered_marker_line_completes_a_diagnostic(self):
        marker = 'readyaend'
        self.assertFalse(observer.diagnostic_done('[liveuser] echo ' + marker, marker))
        self.assertFalse(observer.diagnostic_done(marker + 'partial', marker))
        self.assertTrue(observer.diagnostic_done('[liveuser] echo ' + marker + '\n' + marker + '\n[liveuser]', marker))

    def test_resource_requests_are_bounded_before_output_or_vm_creation(self):
        for memory, cpu in ((0, 2), (1024, 2), (4096, 0), (8192, 100), (True, 2), (4096, True)):
            with self.subTest(memory=memory, cpu=cpu), self.assertRaisesRegex(ValueError, 'bounded'):
                observer.observe('not-an-image.iso', 'not-an-output', 30, memory_mib=memory, processors=cpu)

    def test_events_do_not_replace_matching_command_responses(self):
        connection = Connection([{"QMP": {}}, {"event": "RESUME"}, {"id": 1, "return": {}}, {"id": 2, "return": {"status": "running"}}])
        qmp = observer.Qmp(connection)
        self.assertEqual(qmp.execute("query-status"), {"status": "running"})
        self.assertEqual(connection.sent, [{"execute": "qmp_capabilities", "id": 1}, {"execute": "query-status", "id": 2}])

    def test_missing_greeting_wrong_response_and_command_failure_are_refused(self):
        for messages in [[{"return": {}}], [{"QMP": {}}, {"id": 2, "return": {}}], [{"QMP": {}}, {"id": 1, "error": {"desc": "fixture"}}]]:
            with self.assertRaises((ValueError, RuntimeError)):
                observer.Qmp(Connection(messages))

    def test_observer_refuses_arbitrary_system_image(self):
        with self.assertRaises(ValueError):
            observer.observe(Path(__file__), Path("reports/fixture"), 30)

    def test_lab_typing_uses_qmp_keys_and_refuses_shell_punctuation(self):
        class Commands:
            def __init__(self):
                self.commands = []
            def execute(self, command, arguments):
                self.commands.append((command, arguments))
        qmp = Commands()
        with patch.object(observer.time, "sleep"):
            observer.type_command(qmp, "a -n 2")
        self.assertEqual([c[1]["keys"][0]["data"] for c in qmp.commands], ["a", "spc", "minus", "n", "spc", "2", "ret"])
        self.assertTrue(all(c[0] == "send-key" for c in qmp.commands))
        with self.assertRaises(ValueError):
            observer.type_command(qmp, "a; b")
        with patch.object(observer.time, "sleep"):
            for _, command in observer.DIAGNOSTIC_COMMANDS:
                observer.type_command(qmp, command)


if __name__ == "__main__":
    unittest.main()
