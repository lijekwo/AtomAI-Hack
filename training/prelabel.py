"""Generate draft boxes using FruitTally and its local Ollama model."""
import argparse
import hashlib
import json
import subprocess
import tempfile
from pathlib import Path

from detector import CLASSES, SUFFIXES, yolo_line


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--photos", type=Path, required=True)
    parser.add_argument("--exe", type=Path, required=True)
    parser.add_argument("--out", type=Path, required=True)
    parser.add_argument("--existing", type=Path, help="Seed the first run with the latest manual export")
    parser.add_argument("--limit", type=int, help="Maximum new photos to attempt")
    args = parser.parse_args()
    exe = args.exe.resolve(strict=True)
    paths = [(split, path) for split in ("train", "val")
             for path in sorted((args.photos / split).rglob("*"))
             if path.is_file() and path.suffix.lower() in SUFFIXES]
    if not paths:
        parser.error("No JPEG/PNG photos in train or val")
    if args.out.exists() and not args.out.is_file():
        parser.error("Output must be a JSON file")
    seed = args.out if args.out.exists() else args.existing
    document = json.loads(seed.read_text(encoding="utf-8-sig")) if seed else {"version": 1, "images": []}
    if document["version"] != 1:
        raise ValueError("Unsupported annotation version")
    records = {r["sha256"]: r for r in document["images"]}
    if len(records) != len(document["images"]):
        raise ValueError("Duplicate annotation IDs")
    args.out.parent.mkdir(parents=True, exist_ok=True)
    failures = attempts = 0
    with tempfile.TemporaryDirectory(dir=args.out.parent) as temp:
        result_file = Path(temp) / "response.json"
        checkpoint = Path(temp) / "checkpoint.json"
        for split, path in paths:
            digest = hashlib.sha256(path.read_bytes()).hexdigest()
            if digest in records:
                if records[digest]["split"] != split:
                    raise ValueError(f"Photo already belongs to another split: {path}")
                continue
            if args.limit is not None and attempts >= args.limit:
                break
            attempts += 1
            try:
                subprocess.run([str(exe), "--analyze", str(path.resolve()), str(result_file.resolve())],
                               check=True, timeout=330, capture_output=True)
                reply = json.loads(result_file.read_text(encoding="utf-8"))
                boxes = []
                for item in reply["fruits"]:
                    coordinates = [v / 1000 for v in item["box"]]
                    box = dict(zip(("x1", "y1", "x2", "y2"), coordinates, strict=True))
                    box["class_id"] = CLASSES.index(item["fruit"])
                    yolo_line(box)
                    boxes.append(box)
            except (subprocess.SubprocessError, OSError, ValueError, KeyError, TypeError) as error:
                failures += 1
                print(f"FAILED {path}: {error}", flush=True)
                if failures == 1 and attempts == 1:
                    break
                continue
            finally:
                result_file.unlink(missing_ok=True)
            records[digest] = dict(sha256=digest, file=path.name, split=split, boxes=boxes, reviewed=False)
            document["images"] = list(records.values())
            checkpoint.write_text(json.dumps(document, ensure_ascii=False, indent=2), encoding="utf-8")
            checkpoint.replace(args.out)
            print(f"{split}/{path.name}: {len(boxes)} draft boxes", flush=True)
    return int(failures > 0)


if __name__ == "__main__":
    raise SystemExit(main())
