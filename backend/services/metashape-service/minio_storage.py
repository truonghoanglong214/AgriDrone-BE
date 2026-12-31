import hashlib
import logging
import os
import time
from datetime import timedelta
from typing import Optional
import urllib3
from minio import Minio
from minio.error import S3Error
from config import settings

logger = logging.getLogger("metashape-service.minio")

DOWNLOAD_CHUNK_SIZE = 8 * 1024 * 1024  # 8 MB ranged chunks for resilient WAN downloads
MAX_CONSECUTIVE_RETRIES = 6
MAX_TOTAL_RETRIES = 30

class MinioStorage:
    def __init__(self):
        self.client = Minio(
            endpoint=settings.minio_endpoint,
            access_key=settings.minio_access_key,
            secret_key=settings.minio_secret_key,
            secure=settings.minio_secure,
            region=settings.minio_region
        )
        self.bucket = settings.minio_bucket
        self._bucket_checked = False

    def _ensure_bucket(self):
        if self._bucket_checked:
            return
        try:
            if not self.client.bucket_exists(self.bucket):
                self.client.make_bucket(self.bucket)
            self._bucket_checked = True
        except Exception:
            pass

    def download_file(self, object_name: str, local_path: str):
        # Strip bucket prefix if passed e.g. minio://bucket/key or s3://bucket/key
        clean_key = object_name
        if "://" in clean_key:
            parts = clean_key.split("://", 1)[1]
            if "/" in parts:
                clean_key = parts.split("/", 1)[1]

        os.makedirs(os.path.dirname(os.path.abspath(local_path)), exist_ok=True)
        total_size = self.client.stat_object(self.bucket, clean_key).size
        tmp_path = f"{local_path}.part"
        written = 0
        consecutive_retries = 0
        total_retries = 0

        try:
            with open(tmp_path, "wb") as dst:
                while written < total_size:
                    req_len = min(DOWNLOAD_CHUNK_SIZE, total_size - written)
                    resp = None
                    chunk_read = 0
                    try:
                        resp = self.client.get_object(
                            self.bucket,
                            clean_key,
                            offset=written,
                            length=req_len,
                        )
                        for data in resp.stream(amt=1024 * 1024):
                            if data:
                                dst.write(data)
                                written += len(data)
                                chunk_read += len(data)
                        if chunk_read == 0:
                            raise urllib3.exceptions.IncompleteRead(written, total_size - written)
                        consecutive_retries = 0
                    except (urllib3.exceptions.HTTPError, OSError) as exc:
                        total_retries += 1
                        consecutive_retries = 1 if chunk_read > 0 else consecutive_retries + 1
                        if consecutive_retries > MAX_CONSECUTIVE_RETRIES or total_retries > MAX_TOTAL_RETRIES:
                            raise
                        delay = min(2 ** (consecutive_retries - 1), 8)
                        logger.warning(
                            "MinIO download interrupted for %s at %d/%d bytes (%s); resuming in %ds (%d/%d)...",
                            clean_key, written, total_size, exc, delay, total_retries, MAX_TOTAL_RETRIES,
                        )
                        time.sleep(delay)
                    finally:
                        if resp is not None:
                            resp.close()
                            resp.release_conn()
            os.replace(tmp_path, local_path)
        except Exception:
            if os.path.exists(tmp_path):
                try:
                    os.remove(tmp_path)
                except OSError:
                    pass
            raise

    def upload_file(self, local_path: str, object_name: str, content_type: str = "application/octet-stream") -> tuple[int, str]:
        """Uploads a file to MinIO and returns (size_bytes, sha256_checksum)."""
        file_size = os.path.getsize(local_path)
        sha256 = hashlib.sha256()
        with open(local_path, "rb") as f:
            for chunk in iter(lambda: f.read(1024 * 1024), b""):
                sha256.update(chunk)
        checksum = sha256.hexdigest()

        self.client.fput_object(
            bucket_name=self.bucket,
            object_name=object_name,
            file_path=local_path,
            content_type=content_type
        )
        return file_size, checksum

    def get_presigned_url(self, object_name: str, expires_hours: int = 2) -> Optional[str]:
        try:
            return self.client.presigned_get_object(
                bucket_name=self.bucket,
                object_name=object_name,
                expires=timedelta(hours=expires_hours)
            )
        except Exception:
            return None

    def delete_file(self, object_name: str):
        clean_key = object_name
        if "://" in clean_key:
            parts = clean_key.split("://", 1)[1]
            if "/" in parts:
                clean_key = parts.split("/", 1)[1]
        try:
            self.client.remove_object(self.bucket, clean_key)
        except Exception:
            pass

    def delete_files(self, object_names: list[str]):
        for obj in object_names:
            self.delete_file(obj)

minio_storage = MinioStorage()
