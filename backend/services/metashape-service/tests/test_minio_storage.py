import os
import tempfile
import unittest
from types import SimpleNamespace
from unittest.mock import patch

import urllib3

from minio_storage import MinioStorage


class _FlakyResponse:
    def __init__(self, chunks, fail_after_chunks=False):
        self._chunks = list(chunks)
        self._fail = fail_after_chunks
        self.closed = False
        self.released = False

    def stream(self, amt=1024 * 1024):
        for chunk in self._chunks:
            yield chunk
        if self._fail:
            raise urllib3.exceptions.ProtocolError(
                "Connection broken",
                urllib3.exceptions.IncompleteRead(sum(len(c) for c in self._chunks), 999),
            )

    def close(self):
        self.closed = True

    def release_conn(self):
        self.released = True


class _FakeMinioClient:
    def __init__(self, payload: bytes, fail_on_calls: set[int]):
        self.payload = payload
        self.fail_on_calls = set(fail_on_calls)
        self.calls = []

    def stat_object(self, bucket, key):
        return SimpleNamespace(size=len(self.payload))

    def get_object(self, bucket, key, offset=0, length=0):
        call_index = len(self.calls)
        self.calls.append((offset, length))
        data = self.payload[offset : offset + length]
        if call_index in self.fail_on_calls:
            partial = data[: max(1, len(data) // 3)]
            return _FlakyResponse([partial], fail_after_chunks=True)
        return _FlakyResponse([data[: len(data) // 2], data[len(data) // 2 :]], fail_after_chunks=False)


class MinioStorageDownloadTests(unittest.TestCase):
    def test_download_file_resumes_after_incomplete_read(self):
        payload = bytes((i % 251 for i in range(25 * 1024)))
        fake_client = _FakeMinioClient(payload, fail_on_calls={0, 2})

        storage = MinioStorage.__new__(MinioStorage)
        storage.client = fake_client
        storage.bucket = "agridrone-media"
        storage._bucket_checked = True

        with tempfile.TemporaryDirectory() as tmp_dir:
            target = os.path.join(tmp_dir, "orthophoto.tif")
            with patch("minio_storage.DOWNLOAD_CHUNK_SIZE", 8 * 1024), patch("minio_storage.time.sleep"):
                storage.download_file("minio://agridrone-media/tenants/t1/media/m1/orthophoto.tif", target)

            with open(target, "rb") as f:
                self.assertEqual(f.read(), payload)
            self.assertFalse(os.path.exists(f"{target}.part"))
            self.assertGreaterEqual(len(fake_client.calls), 5)

    def test_download_file_handles_empty_object(self):
        fake_client = _FakeMinioClient(b"", fail_on_calls=set())
        storage = MinioStorage.__new__(MinioStorage)
        storage.client = fake_client
        storage.bucket = "agridrone-media"
        storage._bucket_checked = True

        with tempfile.TemporaryDirectory() as tmp_dir:
            target = os.path.join(tmp_dir, "empty.tif")
            storage.download_file("empty.tif", target)
            self.assertEqual(os.path.getsize(target), 0)
            self.assertEqual(fake_client.calls, [])


if __name__ == "__main__":
    unittest.main()
