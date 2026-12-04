import hashlib
import json
import tempfile
import unittest
from pathlib import Path
from detector import inventory, yolo_line


class DatasetTest(unittest.TestCase):
    def test_boxes(self):
        valid = dict(class_id=3, x1=0, y1=0, x2=1, y2=1)
        self.assertEqual(yolo_line(valid), "3 0.500000000 0.500000000 1.000000000 1.000000000")
        for change in (dict(x1=1), dict(class_id=4), dict(y2=float("nan"))):
            with self.assertRaises(ValueError):
                yolo_line(dict(valid, **change))

    def test_quotas_confirmation_and_duplicate(self):
        with tempfile.TemporaryDirectory() as temp:
            root = Path(temp)
            entries = []
            for split, count, negatives in (("train", 150, 30), ("val", 50, 10)):
                (root/split).mkdir()
                for i in range(count):
                    path = root/split/f"{i}.jpg"
                    payload = f"{split}/{i}".encode()
                    path.write_bytes(payload)  # Only the hash is used during inventory.
                    boxes = [] if i < negatives else [dict(class_id=k,x1=0,y1=0,x2=1,y2=1) for k in range(4)]
                    entries.append(dict(sha256=hashlib.sha256(payload).hexdigest(), boxes=boxes, split=split, reviewed=True))
            labels = root/"labels.json"
            labels.write_text(json.dumps(dict(version=1,images=entries)))
            rows, stats, errors = inventory(root, labels)
            self.assertEqual((len(rows), errors, stats["val"]["negative"]), (200, [], 10))
            entries[0]["reviewed"] = False
            labels.write_text(json.dumps(dict(version=1,images=entries)))
            (root/"val"/"copy.png").write_bytes((root/"train"/"1.jpg").read_bytes())
            errors = inventory(root, labels)[2]
            self.assertTrue(any("confirmation" in e for e in errors))
            self.assertTrue(any("Duplicate" in e for e in errors))


if __name__ == "__main__":
    unittest.main()
