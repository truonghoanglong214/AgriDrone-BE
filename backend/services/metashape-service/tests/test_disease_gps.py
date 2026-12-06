"""GPS regressions; no reconstruction, inference or object-storage calls."""
import tempfile
import unittest
from pathlib import Path
from types import SimpleNamespace
from unittest.mock import Mock, patch

from PIL import Image

import main
from models import DiseaseDetectMissionRequest, ImageItem, TelemetryPointItem


class DiseaseGpsTests(unittest.TestCase):
    def setUp(self):
        self.directory = tempfile.TemporaryDirectory()
        self.addCleanup(self.directory.cleanup)
        self.image = Path(self.directory.name) / "capture.jpg"

    def write_image(self, gps=None):
        exif = Image.Exif()
        if gps is not None:
            exif[34853] = gps
        Image.new("RGB", (16, 16)).save(self.image, exif=exif)

    def test_reads_gps_without_optional_piexif(self):
        self.write_image({1: "N", 2: (10.0, 27.0, 42.0),
                          3: "E", 4: (106.0, 29.0, 38.0)})
        with patch.dict("sys.modules", {"piexif": None}):
            latitude, longitude = main.extract_exif_gps(str(self.image))
        self.assertAlmostEqual(latitude, 10.4616666667)
        self.assertAlmostEqual(longitude, 106.4938888889)

    def test_respects_southern_and_western_references(self):
        self.write_image({1: "S", 2: (10.0, 0.0, 0.0),
                          3: "W", 4: (106.0, 0.0, 0.0)})
        self.assertEqual(main.extract_exif_gps(str(self.image)), (-10.0, -106.0))

    def test_missing_incomplete_and_invalid_gps_are_unavailable(self):
        for gps in (None, {1: "N", 2: (10.0, 0.0, 0.0)},
                    {1: "X", 2: (10.0, 0.0, 0.0), 3: "E", 4: (106.0, 0.0, 0.0)},
                    {1: "N", 2: (91.0, 0.0, 0.0), 3: "E", 4: (106.0, 0.0, 0.0)}):
            with self.subTest(gps=gps):
                self.write_image(gps)
                self.assertIsNone(main.extract_exif_gps(str(self.image)))

    def test_explicit_zero_coordinates_are_not_missing_metadata(self):
        self.write_image({1: "N", 2: (0.0, 0.0, 0.0),
                          3: "E", 4: (0.0, 0.0, 0.0)})
        self.assertEqual(main.extract_exif_gps(str(self.image)), (0.0, 0.0))

    def test_missing_gps_stops_before_inference_or_export(self):
        self.write_image()
        detector = Mock(names={}, ckpt_path="best_disease.pt",
                        predict=Mock(return_value=[SimpleNamespace(boxes=[])]))
        storage = Mock()
        request = DiseaseDetectMissionRequest(
            mission_id="missing-gps-test", tenant_id="test",
            images=[ImageItem(storage_key=str(self.image), url=None)])
        with patch.object(main.settings, "temp_dir", self.directory.name), \
                patch.object(main, "get_disease_model", return_value=detector), \
                patch.object(main, "minio_storage", storage):
            with self.assertRaises(main.HTTPException) as error:
                main.detect_mission_diseases(request)
        self.assertEqual(error.exception.status_code, 422)
        self.assertIn("GPS", error.exception.detail)
        detector.predict.assert_not_called()
        storage.upload_file.assert_not_called()

    def test_detections_carry_minio_storage_keys_not_only_internal_names(self):
        # .NET nối detection với media đã đăng ký bằng khóa MinIO; tên nội bộ img_XXXX không khớp được.
        self.write_image({1: "N", 2: (10.0, 27.0, 42.0), 3: "E", 4: (106.0, 29.0, 38.0)})
        tensor = lambda *values: [SimpleNamespace(tolist=lambda: list(values))]
        box = SimpleNamespace(xywh=tensor(8, 8, 4, 4), xyxy=tensor(6, 6, 10, 10), conf=[0.9], cls=[0])
        import numpy as np
        result = SimpleNamespace(boxes=[box], plot=lambda: np.zeros((16, 16, 3), dtype=np.uint8))
        detector = Mock(names={0: "Disease_Brown_Spot"}, ckpt_path="best_disease.pt", predict=Mock(return_value=[result]))
        storage = Mock(get_presigned_url=Mock(return_value="http://signed"))
        request = DiseaseDetectMissionRequest(
            mission_id="storage-key-test", tenant_id="t1",
            images=[ImageItem(storage_key=str(self.image), url=None)])
        with patch.object(main.settings, "temp_dir", self.directory.name), \
                patch.object(main, "get_disease_model", return_value=detector), \
                patch.object(main, "minio_storage", storage):
            response = main.detect_mission_diseases(request)
        detection = response.detections[0]
        self.assertRegex(detection.image_name, r"^img_0000_[0-9a-f]{10}\.jpg$")
        self.assertEqual(detection.source_storage_key, str(self.image))
        # Mỗi lần chạy một thư mục riêng (không ghi đè bằng chứng của lần trước).
        self.assertRegex(detection.annotated_storage_key or "",
                         r"^tenants/t1/media/storage-key-test/disease/[0-9a-f]{32}/annotated/annotated_img_0000_[0-9a-f]{10}\.jpg$")
        self.assertRegex(detection.crop_storage_key or "",
                         r"^tenants/t1/media/storage-key-test/disease/[0-9a-f]{32}/crops/crop_0001_Disease_Brown_Spot\.jpg$")
        self.assertRegex(detection.annotated_sha256 or "", r"^[0-9a-f]{64}$")
        self.assertRegex(detection.crop_sha256 or "", r"^[0-9a-f]{64}$")

    def test_failed_uploads_leave_storage_keys_empty(self):
        self.write_image({1: "N", 2: (10.0, 27.0, 42.0), 3: "E", 4: (106.0, 29.0, 38.0)})
        tensor = lambda *values: [SimpleNamespace(tolist=lambda: list(values))]
        box = SimpleNamespace(xywh=tensor(8, 8, 4, 4), xyxy=tensor(6, 6, 10, 10), conf=[0.9], cls=[0])
        import numpy as np
        result = SimpleNamespace(boxes=[box], plot=lambda: np.zeros((16, 16, 3), dtype=np.uint8))
        detector = Mock(names={0: "Disease_Brown_Spot"}, ckpt_path="best_disease.pt", predict=Mock(return_value=[result]))
        storage = Mock(upload_file=Mock(side_effect=RuntimeError("minio down")), get_presigned_url=Mock(return_value=None))
        request = DiseaseDetectMissionRequest(
            mission_id="storage-fail-test", tenant_id="t1",
            images=[ImageItem(storage_key=str(self.image), url=None)])
        with patch.object(main.settings, "temp_dir", self.directory.name), \
                patch.object(main, "get_disease_model", return_value=detector), \
                patch.object(main, "minio_storage", storage):
            detection = main.detect_mission_diseases(request).detections[0]
        self.assertEqual(detection.source_storage_key, str(self.image))
        self.assertIsNone(detection.annotated_storage_key)
        self.assertIsNone(detection.crop_storage_key)
        self.assertIsNone(detection.annotated_sha256)
        self.assertIsNone(detection.crop_sha256)

    def test_progress_is_reported_while_detecting_and_cleared_after(self):
        self.write_image({1: "N", 2: (10.0, 27.0, 42.0), 3: "E", 4: (106.0, 29.0, 38.0)})
        seen = []

        def predict(**_):
            seen.append(main.get_disease_progress("progress-test"))
            return [SimpleNamespace(boxes=[])]

        detector = Mock(names={}, ckpt_path="best_disease.pt", predict=Mock(side_effect=predict))
        request = DiseaseDetectMissionRequest(
            mission_id="progress-test", tenant_id="t1",
            images=[ImageItem(storage_key=str(self.image), url=None)])
        with patch.object(main.settings, "temp_dir", self.directory.name), \
                patch.object(main, "get_disease_model", return_value=detector), \
                patch.object(main, "minio_storage", Mock(get_presigned_url=Mock(return_value=None))):
            main.detect_mission_diseases(request)
        self.assertEqual(seen[0]["phase"], "DETECTING")
        self.assertEqual((seen[0]["processed_images"], seen[0]["total_images"]), (0, 1))
        with self.assertRaises(main.HTTPException) as error:
            main.get_disease_progress("progress-test")
        self.assertEqual(error.exception.status_code, 404)

    def test_telemetry_gps_overrides_existing_exif_and_unmatched_keeps_exif(self):
        matched_img = Path(self.directory.name) / "matched.jpg"
        unmatched_img = Path(self.directory.name) / "unmatched.jpg"

        for path, dt_str in ((matched_img, "2026:12:06 10:00:05"), (unmatched_img, "2026:12:06 10:05:00")):
            exif = Image.Exif()
            exif[306] = dt_str
            exif[34853] = {1: "N", 2: (10.0, 0.0, 0.0), 3: "E", 4: (106.0, 0.0, 0.0)}
            Image.new("RGB", (16, 16)).save(path, exif=exif)

        telemetry = [
            TelemetryPointItem(timestamp="2026-12-06 10:00:04", lat=11.1234, lon=107.5678, alt=25.0),
            TelemetryPointItem(timestamp="2026-12-06 10:00:06", lat=11.2000, lon=107.6000, alt=26.0),
        ]

        overrides = main.geotag_local_images_from_telemetry(
            [str(matched_img), str(unmatched_img)],
            telemetry,
            max_diff_seconds=3.0,
        )

        self.assertIn(str(matched_img), overrides)
        self.assertAlmostEqual(overrides[str(matched_img)][0], 11.1234, places=4)
        self.assertAlmostEqual(overrides[str(matched_img)][1], 107.5678, places=4)
        self.assertNotIn(str(unmatched_img), overrides)

        matched_lat, matched_lon = main.extract_exif_gps(str(matched_img))
        self.assertAlmostEqual(matched_lat, 11.1234, places=4)
        self.assertAlmostEqual(matched_lon, 107.5678, places=4)
        self.assertEqual(main.extract_exif_gps(str(unmatched_img)), (10.0, 106.0))

    def test_disease_detection_prioritizes_telemetry_over_exif_gps(self):
        exif = Image.Exif()
        exif[306] = "2026:12:06 10:00:05"
        exif[34853] = {1: "N", 2: (10.0, 0.0, 0.0), 3: "E", 4: (106.0, 0.0, 0.0)}
        Image.new("RGB", (16, 16)).save(self.image, exif=exif)

        tensor = lambda *values: [SimpleNamespace(tolist=lambda: list(values))]
        box = SimpleNamespace(xywh=tensor(8, 8, 4, 4), xyxy=tensor(6, 6, 10, 10), conf=[0.9], cls=[0])
        import numpy as np
        result = SimpleNamespace(boxes=[box], plot=lambda: np.zeros((16, 16, 3), dtype=np.uint8))
        detector = Mock(names={0: "Disease_Brown_Spot"}, ckpt_path="best_disease.pt", predict=Mock(return_value=[result]))
        storage = Mock(get_presigned_url=Mock(return_value="http://signed"))
        request = DiseaseDetectMissionRequest(
            mission_id="telemetry-priority-test",
            tenant_id="t1",
            images=[ImageItem(storage_key=str(self.image), url=None)],
            telemetry_points=[
                TelemetryPointItem(timestamp="2026-12-06 10:00:04", lat=11.1234, lon=107.5678, alt=25.0),
                TelemetryPointItem(timestamp="2026-12-06 10:00:06", lat=11.2000, lon=107.6000, alt=26.0),
            ],
        )
        with patch.object(main.settings, "temp_dir", self.directory.name), \
                patch.object(main, "get_disease_model", return_value=detector), \
                patch.object(main, "minio_storage", storage):
            response = main.detect_mission_diseases(request)
        detection = response.detections[0]
        self.assertAlmostEqual(detection.latitude, 11.1234, places=4)
        self.assertAlmostEqual(detection.longitude, 107.5678, places=4)


if __name__ == "__main__":
    unittest.main()
