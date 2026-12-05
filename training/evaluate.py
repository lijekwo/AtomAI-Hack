"""Validate a four-class detector, freeze its operating point and predict a folder."""
import argparse
import hashlib
import json
import math
import tempfile
from pathlib import Path

from detector import CLASSES, SUFFIXES

FLOOR = 0.001


def iou(a, b):
    area = max(0, min(a[2], b[2])-max(a[0], b[0])) * max(0, min(a[3], b[3])-max(a[1], b[1]))
    union = (a[2]-a[0])*(a[3]-a[1]) + (b[2]-b[0])*(b[3]-b[1]) - area
    return area/union if union else 0.0


def ranked_matches(frames, label, overlap):
    targets = [[b for k, b in f["truth"] if k == label] for f in frames]
    ranked = [(p["confidence"], i, p["box"]) for i, f in enumerate(frames)
              for p in f["detections"] if p["class"] == label]
    used = [set() for _ in frames]
    outcomes = []
    for score, i, box in sorted(ranked, key=lambda r: -r[0]):
        options = ((iou(box, b), j) for j, b in enumerate(targets[i]) if j not in used[i])
        similarity, j = max(options, default=(0, -1))
        hit = similarity >= overlap
        if hit:
            used[i].add(j)
        outcomes.append((score, hit))
    return sum(map(len, targets)), outcomes


def average_precision(n, outcomes):
    if not n:
        return None
    tp = 0
    envelope = [0.0]*101
    for rank, (_, hit) in enumerate(outcomes, 1):
        tp += hit
        if hit:
            point = 100*tp//n
            envelope[point] = max(envelope[point], tp/rank)
    for i in reversed(range(100)):
        envelope[i] = max(envelope[i], envelope[i+1])
    return sum(envelope)/101


def operating_point(matches, threshold):
    result = {}
    for label, (n, ranked) in matches.items():
        selected = [hit for score, hit in ranked if score >= threshold]
        tp = sum(selected)
        result[label] = dict(TP=tp, FP=len(selected)-tp, FN=n-tp,
                             precision=tp/len(selected) if selected else 0,
                             recall=tp/n if n else 0,
                             F1=2*tp/(n+len(selected)) if n+len(selected) else 0)
    return result


def evaluate(frames, confidence=None):
    if not frames:
        raise ValueError("Empty validation set")
    matches = {k: ranked_matches(frames, k, .5) for k in CLASSES}
    if any(n == 0 for n, _ in matches.values()):
        raise ValueError("Validation needs examples of every class")
    aps = []
    for step in range(10):
        per_class = [average_precision(*((matches[k]) if step == 0 else
                     ranked_matches(frames, k, (50+5*step)/100))) for k in CLASSES]
        aps.append(sum(per_class)/len(CLASSES))
    if confidence is not None and not FLOOR <= confidence <= 1:
        raise ValueError("Invalid confidence threshold")
    candidates = []
    thresholds = [confidence] if confidence is not None else [i/20 for i in range(1, 20)]
    for threshold in thresholds:
        per_class = operating_point(matches, threshold)
        macro = sum(v["F1"] for v in per_class.values())/len(CLASSES)
        candidates.append((macro, threshold, per_class))
    macro, threshold, per_class = max(candidates, key=lambda c: (c[0], -abs(c[1]-.5), c[1]))
    total_errors, class_errors, exact = [], [], 0
    for frame in frames:
        predicted = [p["class"] for p in frame["detections"] if p["confidence"] >= threshold]
        actual = [k for k, _ in frame["truth"]]
        errors = [abs(predicted.count(k)-actual.count(k)) for k in CLASSES]
        total_errors.append(abs(len(predicted)-len(actual)))
        class_errors.extend(errors)
        exact += int(not any(errors))
    return dict(images=len(frames), confidence=threshold, matching_IoU=.5, mAP50=aps[0],
                mAP50_95=sum(aps)/10, per_class=per_class, macro_F1=macro,
                MAE_total=sum(total_errors)/len(frames), MAE_per_class=sum(class_errors)/len(class_errors),
                MAE_by_class={k:sum(class_errors[i::len(CLASSES)])/len(frames) for i,k in enumerate(CLASSES)},
                exact_counts_images=exact)


def truth(path):
    boxes = []
    for row in path.read_text(encoding="utf-8").splitlines():
        k, x, y, w, h = row.split()
        x, y, w, h = map(float, (x, y, w, h))
        idx = int(k)
        if not (0 <= idx < len(CLASSES) and all(math.isfinite(v) for v in (x,y,w,h)) and w>0 and h>0):
            raise ValueError(f"Invalid annotation: {path}")
        boxes.append((CLASSES[idx], [x-w/2, y-h/2, x+w/2, y+h/2]))
    return boxes


def infer(folder, model, config, device):
    paths = sorted(p for p in folder.rglob("*") if p.is_file() and p.suffix.lower() in SUFFIXES)
    if not paths:
        raise ValueError(f"No photos in {folder}")
    if [model.names[i] for i in range(len(model.names))] != list(CLASSES):
        raise ValueError("Expected trained apple, banana, pear, orange weights")
    frames = []
    for p in paths:
        result = model.predict(str(p), imgsz=config["imgsz"], conf=FLOOR, iou=config["nms_iou"],
                               max_det=config["max_det"], device=device, verbose=False)[0]
        boxes = result.boxes
        detections = [dict(**{"class": CLASSES[int(k)]}, confidence=float(c), box=b)
                      for k,c,b in zip(boxes.cls.tolist(), boxes.conf.tolist(), boxes.xyxyn.tolist())]
        frames.append(dict(file=p.relative_to(folder).as_posix(), detections=detections))
    return frames


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    sub = parser.add_subparsers(dest="mode", required=True)
    val = sub.add_parser("validate")
    val.add_argument("--dataset", required=True, type=Path)
    val.add_argument("--imgsz", type=int, default=640)
    val.add_argument("--nms-iou", type=float, default=0.7)
    val.add_argument("--max-det", type=int, default=100)
    val.add_argument("--confidence", type=float, help="Use the same threshold as the app")
    batch = sub.add_parser("predict")
    batch.add_argument("--images", required=True, type=Path)
    batch.add_argument("--lock", required=True, type=Path)
    for command in (val, batch):
        command.add_argument("--weights", required=True, type=Path)
        command.add_argument("--out", required=True, type=Path)
        command.add_argument("--device", default="0")
    args = parser.parse_args()
    from ultralytics import YOLO, __version__
    fingerprint = hashlib.sha256(args.weights.read_bytes()).hexdigest()
    identity = dict(weights_sha256=fingerprint, ultralytics=__version__,
                    confidence_floor=FLOOR, classes=list(CLASSES))
    if args.mode == "predict":
        config = json.loads(args.lock.read_text(encoding="utf-8"))
        if any(config.get(k) != v for k,v in identity.items()):
            raise ValueError("Weights, package version or settings differ from validation")
        threshold = config["confidence"]
        if not 0 < threshold <= 1:
            raise ValueError("Invalid confidence threshold")
    else:
        config = dict(identity, imgsz=args.imgsz, nms_iou=args.nms_iou, max_det=args.max_det)
    if (type(config["imgsz"]) is not int or config["imgsz"] <= 0
            or type(config["max_det"]) is not int or config["max_det"] <= 0
            or not 0 < config["nms_iou"] <= 1):
        raise ValueError("Invalid image size, NMS threshold or detection limit")
    folder = args.dataset/"images"/"val" if args.mode == "validate" else args.images
    frames = infer(folder, YOLO(str(args.weights)), config, args.device)
    outputs = {}
    if args.mode == "validate":
        for f in frames:
            f["truth"] = truth(args.dataset/"labels"/"val"/Path(f["file"]).with_suffix(".txt"))
        report = evaluate(frames, args.confidence)
        threshold = report["confidence"]
        config["confidence"] = threshold
        outputs.update({"metrics.json": report, "settings.json": config})
    for f in frames:
        f.pop("truth", None)
        f["detections"] = [p for p in f["detections"] if p["confidence"] >= threshold]
        f["counts"] = {k:sum(p["class"] == k for p in f["detections"]) for k in CLASSES}
    outputs["predictions.json"] = dict(settings=config, box_format="xyxy_normalized", images=frames)
    dest = args.out.resolve()
    if dest.exists():
        raise FileExistsError(f"Choose a new result folder: {dest}")
    dest.parent.mkdir(parents=True, exist_ok=True)
    with tempfile.TemporaryDirectory(dir=dest.parent) as tmp:
        root = Path(tmp)/"results"
        root.mkdir()
        for name, data in outputs.items():
            (root/name).write_text(json.dumps(data, indent=2), encoding="utf-8")
        root.rename(dest)
    print(dest)


if __name__ == "__main__":
    main()

