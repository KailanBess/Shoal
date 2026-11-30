import hashlib
import importlib.util
from pathlib import Path
import tempfile
import unittest

spec = importlib.util.spec_from_file_location("prepare_download", Path(__file__).resolve().parent.parent / "scripts/prepare-download.py")
download = importlib.util.module_from_spec(spec)
spec.loader.exec_module(download)


class DownloadChecks(unittest.TestCase):
    def test_parts_reconstruct_exact_image_and_hashes(self):
        with tempfile.TemporaryDirectory() as root:
            root = Path(root)
            data = bytes(range(251)) * 17
            image = root / "fixture.iso"
            image.write_bytes(data)
            checksums = root / "SHA256SUMS"
            checksums.write_text(hashlib.sha256(data).hexdigest() + "  fixture.iso\n")
            output = root / "download"
            manifest = download.prepare(image, checksums, output, part_bytes=1000)
            self.assertEqual(b"".join((output / p["name"]).read_bytes() for p in manifest["parts"]), data)
            for p in manifest["parts"]:
                self.assertEqual(download.digest(output / p["name"]), p["sha256"])
                self.assertLessEqual(p["bytes"], 1000)
            with self.assertRaises(ValueError):
                download.prepare(image, checksums, output)
            checksums.write_text("0" * 64 + "  fixture.iso\n")
            with self.assertRaises(ValueError):
                download.prepare(image, checksums, root / "bad")
            self.assertFalse((root / "bad").exists())


if __name__ == "__main__":
    unittest.main()
