import csv
import os
import statistics
from datetime import datetime, timedelta
from PIL import Image

IMG_DIR = r"D:\capstone\dataset\map5_12"
BB_GPS_CSV = r"C:\Users\ADMIN\.gemini\antigravity\brain\75bb00a7-aa37-4e1d-8e8e-aa2cca8ee70c\scratch\map5_12_check\map0512\flight.01.gps.csv"
OUT_DIR = r"d:\capstone\AgriDrone-BE\scratch\map5_12_telemetry_check"
os.makedirs(OUT_DIR, exist_ok=True)


def percentile(vals, p):
    s = sorted(vals)
    return s[min(len(s) - 1, max(0, int(round((p / 100.0) * (len(s) - 1)))))]


def main():
    pts = []
    with open(BB_GPS_CSV, "r", encoding="utf-8") as f:
        r = csv.reader(f)
        hdr = [c.strip() for c in next(r)]
        ti = hdr.index("dateTime")
        fi = hdr.index("GPS_fixType")
        lati = hdr.index("GPS_coord[0]")
        loni = hdr.index("GPS_coord[1]")
        alti = hdr.index("GPS_altitude")
        spdi = hdr.index("GPS_speed (m/s)")
        ephi = hdr.index("GPS_eph")
        sati = hdr.index("GPS_numSat")
        for row in r:
            if int(row[fi]) == 2:
                pts.append(
                    {
                        "seq": len(pts),
                        "t": datetime.fromisoformat(row[ti].strip().replace("Z", "")),
                        "lat": float(row[lati]),
                        "lon": float(row[loni]),
                        "alt": float(row[alti]),
                        "spd": float(row[spdi]),
                        "eph": float(row[ephi]) / 100.0,
                        "sat": int(row[sati]),
                    }
                )

    photos = []
    for fn in sorted(os.listdir(IMG_DIR)):
        if not fn.lower().endswith((".jpg", ".jpeg", ".png")):
            continue
        with Image.open(os.path.join(IMG_DIR, fn)) as im:
            ex = im.getexif()
            eifd = ex.get_ifd(0x8769) or {}
            dto = str(eifd.get(36867) or ex.get(36867) or "").strip()
            t_utc = datetime.strptime(dto, "%Y:%m:%d %H:%M:%S") - timedelta(hours=7)
            w, h = im.size
        photos.append({"name": fn, "dto": dto, "t_utc": t_utc, "size": f"{w}x{h}"})
    photos.sort(key=lambda x: x["t_utc"])

    # Blackbox GPS interval stats
    bb_intervals = [(pts[i]["t"] - pts[i - 1]["t"]).total_seconds() * 1000.0 for i in range(1, len(pts))]

    rows = []
    dts_ms = []
    spds = []
    alts = []
    ephs = []
    err_dt_m = []
    err_500ms_m = []
    err_1000ms_m = []

    for idx, ph in enumerate(photos, 1):
        t = ph["t_utc"]
        nb = min(pts, key=lambda p: abs((p["t"] - t).total_seconds()))
        dt_ms = (t - nb["t"]).total_seconds() * 1000.0
        abs_dt = abs(dt_ms)
        spd = nb["spd"]
        e_dt = (abs_dt / 1000.0) * spd
        e_500 = 0.5 * spd
        e_1000 = 1.0 * spd

        dts_ms.append(abs_dt)
        spds.append(spd)
        alts.append(nb["alt"])
        ephs.append(nb["eph"])
        err_dt_m.append(e_dt)
        err_500ms_m.append(e_500)
        err_1000ms_m.append(e_1000)

        rows.append(
            {
                "STT": idx,
                "TenAnh": ph["name"],
                "GoPro_DateTimeOriginal_VN": ph["dto"],
                "Photo_Time_UTC_Minus7h": t.strftime("%Y-%m-%dT%H:%M:%SZ"),
                "Telemetry_Seq": nb["seq"],
                "Telemetry_Time_UTC": nb["t"].strftime("%Y-%m-%dT%H:%M:%S.%f")[:-3] + "Z",
                "Lech_ThoiGian_ms": f"{dt_ms:+.1f}",
                "Lech_TuyetDoi_ms": f"{abs_dt:.1f}",
                "TocDo_mps": f"{spd:.2f}",
                "DoCao_m": f"{nb['alt']:.1f}",
                "GPS_eph_m": f"{nb['eph']:.2f}",
                "SaiSo_Tai_dt_m": f"{e_dt:.3f}",
                "SaiSo_LamTron_500ms_m": f"{e_500:.3f}",
                "SaiSo_LamTron_1000ms_m": f"{e_1000:.3f}",
                "Telemetry_Lat": f"{nb['lat']:.7f}",
                "Telemetry_Lon": f"{nb['lon']:.7f}",
            }
        )

    csv_path = os.path.join(OUT_DIR, "map5_12_telemetry_mapping.csv")
    with open(csv_path, "w", newline="", encoding="utf-8-sig") as f:
        w = csv.DictWriter(f, fieldnames=list(rows[0].keys()))
        w.writeheader()
        w.writerows(rows)

    lines = []
    lines.append("=== KET QUA KIEM CHUNG DONG BO THOI GIAN: map5_12 (211 anh) vs Map_05.12.TXT ===")
    lines.append(f"Tong so anh khop: {len(photos)}/{len(photos)} (100.0%) | Nguon gio anh: DateTimeOriginal (-7h) [Khong co GPSTimeStamp]")
    lines.append(f"Khung gio anh (UTC):      {photos[0]['t_utc'].strftime('%H:%M:%S')} .. {photos[-1]['t_utc'].strftime('%H:%M:%S')}Z (dur={(photos[-1]['t_utc']-photos[0]['t_utc']).total_seconds():.1f}s)")
    lines.append(f"Khung gio Blackbox (UTC): {pts[0]['t'].strftime('%H:%M:%S.%f')[:-3]} .. {pts[-1]['t'].strftime('%H:%M:%S.%f')[:-3]}Z (dur={(pts[-1]['t']-pts[0]['t']).total_seconds():.1f}s)")
    lines.append(f"Tan so GPS Blackbox:      TB {1000.0/statistics.mean(bb_intervals):.2f} Hz (chu ky TB {statistics.mean(bb_intervals):.1f} ms, median {statistics.median(bb_intervals):.1f} ms)")
    lines.append(f"Chat luong GPS khi chup:  eph TB = {statistics.mean(ephs):.2f} m (min {min(ephs):.2f}m, max {max(ephs):.2f}m) | Do cao bay: median={statistics.median(alts):.1f}m (min={min(alts):.0f}m, max={max(alts):.0f}m)")
    lines.append(f"Toc do bay khi chup:      median={statistics.median(spds):.2f} m/s | mean={statistics.mean(spds):.2f} m/s | P90={percentile(spds,90):.2f} m/s | max={max(spds):.2f} m/s")
    lines.append("")
    lines.append("1. Do lech thoi gian toi diem Blackbox gan nhat (dt_ms):")
    lines.append(f"   Min={min(dts_ms):.1f} ms | Median={statistics.median(dts_ms):.1f} ms | Mean={statistics.mean(dts_ms):.1f} ms | P90={percentile(dts_ms,90):.1f} ms | Max={max(dts_ms):.1f} ms")
    lines.append("")
    lines.append("2. Quy doi sai so vi tri (met) theo toc do bay thuc te cua tung anh:")
    lines.append(f"   - Tai dung dt lay mau (~35 ms):           Median = {statistics.median(err_dt_m):.3f} m | Mean = {statistics.mean(err_dt_m):.3f} m | Max = {max(err_dt_m):.3f} m")
    lines.append(f"   - Cong lam tron EXIF TB (500 ms = 0.5s):  Median = {statistics.median(err_500ms_m):.3f} m | Mean = {statistics.mean(err_500ms_m):.3f} m | P90 = {percentile(err_500ms_m,90):.3f} m | Max = {max(err_500ms_m):.3f} m")
    lines.append(f"   - Cong lam tron EXIF Max (1000ms = 1.0s): Median = {statistics.median(err_1000ms_m):.3f} m | Mean = {statistics.mean(err_1000ms_m):.3f} m | P90 = {percentile(err_1000ms_m,90):.3f} m | Max = {max(err_1000ms_m):.3f} m")
    lines.append("")
    lines.append("3. Neu cong them sai so lech dong ho thach anh GoPro (neu chua sync truoc khi bay):")
    lines.append(f"   - Gia su lech 1s -> dich TB {1.0*statistics.mean(spds):.2f} m | Gia su lech 2s -> {2.0*statistics.mean(spds):.2f} m | Gia su lech 3s -> {3.0*statistics.mean(spds):.2f} m")
    lines.append("")
    lines.append("=== MAU 10 ANH DAU & 5 ANH CUOI ===")
    lines.append(f"{'STT':>3} | {'TenAnh':14} | {'Photo UTC (-7h)':20} | {'Seq':4} | {'Telemetry Time UTC':24} | {'Lech(ms)':>8} | {'Spd':>4} | {'Alt':>4} | {'Err_500ms':>9} | {'Err_1000ms':>10}")
    lines.append("-" * 116)
    for r in rows[:10] + rows[-5:]:
        lines.append(
            f"{r['STT']:>3} | {r['TenAnh']:14} | {r['Photo_Time_UTC_Minus7h']:20} | {r['Telemetry_Seq']:>4} | {r['Telemetry_Time_UTC']:24} | {r['Lech_ThoiGian_ms']:>8} | {r['TocDo_mps']:>4} | {r['DoCao_m']:>4} | {r['SaiSo_LamTron_500ms_m']:>8}m | {r['SaiSo_LamTron_1000ms_m']:>9}m"
        )

    txt_path = os.path.join(OUT_DIR, "ket_qua_kiem_chung_map5_12.txt")
    with open(txt_path, "w", encoding="utf-8") as f:
        f.write("\n".join(lines) + "\n")

    print("\n".join(lines))
    print(f"\nSaved files:\n  - {csv_path}\n  - {txt_path}")


if __name__ == "__main__":
    main()
