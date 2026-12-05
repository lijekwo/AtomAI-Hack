import unittest
from evaluate import CLASSES, average_precision, evaluate, ranked_matches

BOX = [0.1, 0.1, 0.9, 0.9]


def prediction(label, confidence=0.9):
    return {"class": label, "confidence": confidence, "box": BOX}


class MetricsTest(unittest.TestCase):
    def test_perfect_plus_empty(self):
        frames = [{"truth": [(k, BOX)], "detections": [prediction(k)]} for k in CLASSES]
        frames.append({"truth": [], "detections": []})
        report = evaluate(frames)
        self.assertEqual((report["mAP50"], report["mAP50_95"], report["macro_F1"]), (1, 1, 1))
        self.assertEqual((report["MAE_total"], report["exact_counts_images"]), (0, 5))

    def test_duplicate_missed_and_negative(self):
        frames = [{"truth":[("banana", BOX), ("banana", [0,0,.05,.05])],
                   "detections":[prediction("banana"), prediction("banana", .8)]},
                  {"truth":[], "detections":[prediction("banana", .6)]}]
        n, ranked = ranked_matches(frames, "banana", .5)
        self.assertEqual((n, [hit for _, hit in ranked]), (2, [True, False, False]))
        self.assertAlmostEqual(average_precision(n, ranked), 51/101)

    def test_wrong_class_same_total(self):
        frames = [{"truth":[(k, BOX)], "detections":[prediction(k)]} for k in CLASSES]
        frames[0]["detections"] = [prediction("pear")]
        score = evaluate(frames)
        self.assertEqual(score["MAE_total"], 0)
        self.assertEqual(score["MAE_per_class"], 2/16)
        self.assertEqual(score["exact_counts_images"], 3)

    def test_working_threshold(self):
        frames = [{"truth":[(k, BOX)], "detections":[prediction(k,.41)]} for k in CLASSES]
        frames.append({"truth":[], "detections":[prediction("apple",.36)]})
        report = evaluate(frames)
        self.assertEqual(report["confidence"], .4)
        self.assertEqual(report["macro_F1"], 1)

