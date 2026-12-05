"""Desktop adapter. Reads an image from stdin and writes four-class detections."""
import hashlib
import io
import json
import sys
from pathlib import Path


def main():
    from PIL import Image, ImageOps
    from ultralytics import YOLO, __version__

    weights = Path(__file__).resolve().with_name("best.pt")
    lock = weights.with_name("settings.json")
    options = {"imgsz": 640, "iou": 0.7, "conf": 0.25, "max_det": 100}
    if lock.exists():
        settings = json.loads(lock.read_text(encoding="utf-8"))
        if settings["weights_sha256"] != hashlib.sha256(weights.read_bytes()).hexdigest() or settings["ultralytics"] != __version__:
            raise ValueError("Weights or Ultralytics version differs from settings.json")
        options.update(imgsz=settings["imgsz"], iou=settings["nms_iou"], conf=settings["confidence"], max_det=settings["max_det"])
    model = YOLO(str(weights))
    names = ["apple", "banana", "pear", "orange"]
    if list(model.names.values()) != names:
        raise ValueError("Expected apple, banana, pear, orange weights")
    with Image.open(io.BytesIO(sys.stdin.buffer.read())) as source:
        results = model.predict(ImageOps.exif_transpose(source).convert("RGB"), verbose=False, **options)
    fruits = []
    for box in results[0].boxes:
        fruits.append(dict(fruit=names[int(box.cls.item())], confidence=float(box.conf.item()),
                           box=[round(float(v)*1000) for v in box.xyxyn[0].tolist()]))
    print(json.dumps({"fruits": fruits}))


if __name__ == "__main__":
    main()

