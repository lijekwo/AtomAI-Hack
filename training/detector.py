"""Prepare or train the four-class FruitTally detector."""
import argparse
import hashlib
import json
import math
import sys
import tempfile
from pathlib import Path

CLASSES = ("apple", "banana", "pear", "orange")
SUFFIXES = {".jpg", ".jpeg", ".png"}


def yolo_line(box):
    label = box["class_id"]
    if type(label) is not int or not 0 <= label < len(CLASSES):
        raise ValueError("Invalid class ID")
    x1, y1, x2, y2 = (box[k] for k in ("x1", "y1", "x2", "y2"))
    if not all(type(v) in (int, float) and math.isfinite(v) for v in (x1, y1, x2, y2)):
        raise ValueError("Non-numeric box")
    if not (0 <= x1 < x2 <= 1 and 0 <= y1 < y2 <= 1):
        raise ValueError("Invalid box bounds")
    values = ((x1+x2)/2, (y1+y2)/2, x2-x1, y2-y1)
    return str(label) + " " + " ".join(f"{v:.9f}" for v in values)


def inventory(source, labels):
    document = json.loads(labels.read_text(encoding="utf-8-sig"))
    if document.get("version") != 1:
        raise ValueError("Unsupported annotation version")
    entries = {r["sha256"]: r for r in document["images"]}
    if len(entries) != len(document["images"]):
        raise ValueError("Repeated annotation ID")
    seen, rows, errors = {}, [], []
    stats = {}
    for split, minimum, negatives, per_class in (("train",150,30,40),("val",50,10,15)):
        counts = [0] * len(CLASSES)
        empty = positive = 0
        for path in sorted((source/split).rglob("*")):
            if not path.is_file() or path.suffix.lower() not in SUFFIXES:
                continue
            digest = hashlib.sha256(path.read_bytes()).hexdigest()
            if digest in seen:
                errors.append(f"Duplicate photo: {seen[digest]} / {path}")
                continue
            seen[digest] = path
            record = entries.get(digest)
            if not record or record.get("reviewed") is not True or record.get("split") != split:
                errors.append(f"{path}: missing confirmation or wrong split")
                continue
            try:
                boxes = record["boxes"]
                if not isinstance(boxes, list):
                    raise ValueError("Expected a list of boxes")
                lines = [yolo_line(b) for b in boxes]
            except (ValueError, TypeError, KeyError) as exc:
                errors.append(f"{path}: {exc}")
                continue
            for b in boxes:
                counts[b["class_id"]] += 1
            empty += int(not boxes)
            positive += int(bool(boxes))
            rows.append((split, path, digest, lines))
        stats[split] = dict(photos=empty+positive, positive=positive, negative=empty,
                            objects=dict(zip(CLASSES, counts)))
        if empty+positive < minimum or empty < negatives or min(counts) < per_class:
            errors.append(f"{split}: need {minimum} photos, {negatives} negatives, {per_class} of each class")
    if sum(s["positive"] for s in stats.values()) < 160:
        errors.append("Need at least 160 positive photos")
    for fruit in CLASSES:
        if sum(s["objects"][fruit] for s in stats.values()) < 60:
            errors.append(f"Need at least 60 instances: {fruit}")
    if entries.keys() - seen.keys():
        errors.append("JSON includes images missing from the two photo folders")
    return rows, stats, errors


def prepare(args):
    rows, stats, errors = inventory(args.photos, args.labels)
    print(json.dumps(stats, indent=2))
    if errors:
        raise ValueError("\n".join(errors))
    if args.check_only:
        return
    from PIL import Image, ImageOps
    dest = args.output.resolve()
    if dest.exists():
        raise ValueError(f"Choose a new output directory: {dest}")
    dest.parent.mkdir(parents=True, exist_ok=True)
    with tempfile.TemporaryDirectory(dir=dest.parent) as temp:
        root = Path(temp)/"dataset"
        for split, path, digest, lines in rows:
            images, labels = root/"images"/split, root/"labels"/split
            images.mkdir(parents=True, exist_ok=True)
            labels.mkdir(parents=True, exist_ok=True)
            with Image.open(path) as image:
                # Browsers display oriented pictures. Bake that orientation into the training copy.
                frame = ImageOps.exif_transpose(image).convert("RGB")
                frame.save(images/(digest+".jpg"), quality=95)
            (labels/(digest+".txt")).write_text("\n".join(lines), encoding="utf-8")
        config = {"path":dest.as_posix(), "train":"images/train", "val":"images/val", "names":list(CLASSES)}
        (root/"data.yaml").write_text(json.dumps(config), encoding="utf-8")
        (root/"dataset-report.json").write_text(json.dumps(stats, indent=2), encoding="utf-8")
        root.rename(dest)


def train(args):
    from ultralytics import YOLO
    model = YOLO(args.weights)
    model.train(data=str(args.data.resolve()), epochs=args.epochs, imgsz=640, batch=args.batch,
                device=args.device, seed=42, workers=2, project=str(args.runs.resolve()), name="fruit")
    print("Run:", model.trainer.save_dir)


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    subs = parser.add_subparsers(dest="command", required=True)
    prep = subs.add_parser("prepare")
    prep.add_argument("--photos", type=Path, required=True)
    prep.add_argument("--labels", type=Path, required=True)
    prep.add_argument("--output", type=Path, default=Path("fruit-dataset"))
    prep.add_argument("--check-only", action="store_true")
    fit = subs.add_parser("train")
    fit.add_argument("--data", type=Path, default=Path("fruit-dataset/data.yaml"))
    fit.add_argument("--weights", default="yolo11n.pt")
    fit.add_argument("--epochs", type=int, default=30)
    fit.add_argument("--batch", type=int, default=4)
    fit.add_argument("--device", default="0")
    fit.add_argument("--runs", type=Path, default=Path("runs"))
    args = parser.parse_args()
    (prepare if args.command == "prepare" else train)(args)


if __name__ == "__main__":
    try:
        main()
    except (ValueError, KeyError, OSError, ImportError) as error:
        sys.exit(str(error))
