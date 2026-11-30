import importlib.util
import io
import json
from pathlib import Path
import unittest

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


if __name__ == "__main__":
    unittest.main()
