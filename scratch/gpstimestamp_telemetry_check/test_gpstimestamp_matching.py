import csv
import math
import os
import statistics
from datetime import datetime, timedelta
from PIL import Image

IMG_DIR = r"D:\capstone\dataset\Benh_26-12"
BB_DIR = r"C:\Users\ADMIN\.gemini\antigravity\brain\75bb00a7-aa37-4e1d-8e8e-aa2cca8ee70c\scratch\bb_check"
OUT_DIR = r"d:\capstone\AgriDrone-BE\scratch\gpstimestamp_telemetry_check"
os.makedirs(OUT_DIR, exist_ok=True)


def norm(a):
    return ((a % 360.0) + 360.0) % 360.0


def ang_diff(a, b):
    d = norm(b - a)
    return d - 360.0 if d > 180.0 else d


def haversine(lat1, lon1, lat2, lon2):
    R = 6371000.0
    dlat, dlon = math.radians(lat2 - lat1), math.radians(lon2 - lon1)
    a = (
        math.sin(dlat / 2) ** 2
        + math.cos(math.radians(lat1))
        * math.cos(math.radians(lat2))
        * math.sin(dlon / 2) ** 2
    )
    return R * 2 * math.atan2(math.sqrt(a), math.sqrt(1 - a))


def bearing(lat1, lon1, lat2, lon2):
    p1, p2 = math.radians(lat1), math.radians(lat2)
    dl = math.radians(lon2 - lon1)
    y = math.sin(dl) * math.cos(p2)
    x = math.cos(p1) * math.sin(p2) - math.sin(p1) * math.cos(p2) * math.cos(dl)
    return norm(math.degrees(math.atan2(y, x)))


def delta_m(lat1, lon1, lat2, lon2):
    cosl = max(0.01, math.cos(math.radians((lat1 + lat2) * 0.5)))
    return (lat2 - lat1) * 111320.0, (lon2 - lon1) * 111320.0 * cosl


def load_blackbox():
    all_pts = []
    for seg_idx in range(1, 9):
        gps_path = os.path.join(BB_DIR, f"flight.{seg_idx:02d}.gps.csv")
        main_path = os.path.join(BB_DIR, f"flight.{seg_idx:02d}.csv")
        if not os.path.exists(gps_path):
            continue
        att = []
        if os.path.exists(main_path):
            with open(main_path, "r", encoding="utf-8") as f:
                r = csv.reader(f)
                hdr = [c.strip() for c in next(r)]
                ti = hdr.index("dateTime") if "dateTime" in hdr else -1
                yi = hdr.index("attitude[2]") if "attitude[2]" in hdr else -1
                last_t = None
                if ti >= 0 and yi >= 0:
                    for row in r:
                        if len(row) <= max(ti, yi):
                            continue
                        t = datetime.fromisoformat(row[ti].strip().replace("Z", ""))
                        if last_t and (t - last_t).total_seconds() < 0.05:
                            continue
                        att.append((t, norm(float(row[yi]) / 10.0)))
                        last_t = t
        with open(gps_path, "r", encoding="utf-8") as f:
            r = csv.reader(f)
            hdr = [c.strip() for c in next(r)]
            ti = hdr.index("dateTime")
            fi = hdr.index("GPS_fixType")
            lati = hdr.index("GPS_coord[0]")
            loni = hdr.index("GPS_coord[1]")
            spdi = hdr.index("GPS_speed (m/s)")
            ephi = hdr.index("GPS_eph")
            j = 0
            for row in r:
                if int(row[fi]) == 2:
                    t = datetime.fromisoformat(row[ti].strip().replace("Z", ""))
                    while j + 1 < len(att) and abs((att[j + 1][0] - t).total_seconds()) < abs((att[j][0] - t).total_seconds()):
                        j += 1
                    yaw = att[j][1] if (att and abs((att[j][0] - t).total_seconds()) <= 0.5) else None
                    all_pts.append(
                        {
                            "seg": seg_idx,
                            "t": t,
                            "lat": float(row[lati]),
                            "lon": float(row[loni]),
                            "spd": float(row[spdi]),
                            "eph": float(row[ephi]) / 100.0,
                            "yaw": yaw,
                        }
                    )
    all_pts.sort(key=lambda x: x["t"])
    for seq, pt in enumerate(all_pts):
        pt["seq"] = seq
    return all_pts


def build_legs(telemetry, turn_thresh=15.0):
    sessions = []
    cur = [telemetry[0]]
    for pt in telemetry[1:]:
        if (pt["t"] - cur[-1]["t"]).total_seconds() > 5.0:
            sessions.append(cur)
            cur = [pt]
        else:
            cur.append(pt)
    sessions.append(cur)

    legs = []
    for sess in sessions:
        if len(sess) < 2:
            continue
        bearings = []
        for i in range(len(sess)):
            b_idx = i
            for k in range(i - 1, -1, -1):
                if haversine(sess[k]["lat"], sess[k]["lon"], sess[i]["lat"], sess[i]["lon"]) >= 2.0:
                    b_idx = k
                    break
            f_idx = i
            for k in range(i + 1, len(sess)):
                if haversine(sess[i]["lat"], sess[i]["lon"], sess[k]["lat"], sess[k]["lon"]) >= 2.0:
                    f_idx = k
                    break
            if haversine(sess[b_idx]["lat"], sess[b_idx]["lon"], sess[f_idx]["lat"], sess[f_idx]["lon"]) >= 1.5:
                bearings.append((i, bearing(sess[b_idx]["lat"], sess[b_idx]["lon"], sess[f_idx]["lat"], sess[f_idx]["lon"])))
        if len(bearings) < 2:
            continue

        raw_legs = []
        seg_start = 0
        running = bearings[0][1]
        for k in range(1, len(bearings) + 1):
            flush = k == len(bearings)
            if not flush:
                if abs(ang_diff(running, bearings[k][1])) > turn_thresh:
                    flush = True
                else:
                    running = norm(running + ang_diff(running, bearings[k][1]) * 0.15)
            if flush:
                end_k = k - 1
                if end_k > seg_start:
                    i0, i1 = bearings[seg_start][0], bearings[end_k][0]
                    dur = (sess[i1]["t"] - sess[i0]["t"]).total_seconds()
                    length = haversine(sess[i0]["lat"], sess[i0]["lon"], sess[i1]["lat"], sess[i1]["lon"])
                    if dur >= 2.0 and length >= 2.0:
                        raw_legs.append([i0, i1, bearing(sess[i0]["lat"], sess[i0]["lon"], sess[i1]["lat"], sess[i1]["lon"])])
                if k < len(bearings):
                    seg_start = k
                    running = bearings[k][1]

        merged = []
        for rl in raw_legs:
            if merged:
                prev = merged[-1]
                gap_s = (sess[rl[0]]["t"] - sess[prev[1]]["t"]).total_seconds()
                b_diff = abs(ang_diff(prev[2], rl[2]))
                if gap_s <= 4.0 and b_diff <= turn_thresh:
                    p0, p1 = sess[prev[0]], sess[rl[1]]
                    comb_brg = bearing(p0["lat"], p0["lon"], p1["lat"], p1["lon"])
                    rad = math.radians(comb_brg)
                    cn, ce = -math.sin(rad), math.cos(rad)
                    jn, je = delta_m(p0["lat"], p0["lon"], sess[prev[1]]["lat"], sess[prev[1]]["lon"])
                    if abs(jn * cn + je * ce) <= 2.0:
                        prev[1] = rl[1]
                        prev[2] = comb_brg
                        continue
            merged.append(rl)

        for m, (i0, i1, lbrg) in enumerate(merged):
            starts_edge = m == 0
            ends_edge = m == len(merged) - 1
            if starts_edge and i0 > 0:
                if (
                    haversine(sess[0]["lat"], sess[0]["lon"], sess[i0]["lat"], sess[i0]["lon"]) <= 2.5
                    and (sess[i0]["t"] - sess[0]["t"]).total_seconds() <= 10.0
                ):
                    i0 = 0
            if ends_edge and i1 < len(sess) - 1:
                if (
                    haversine(sess[-1]["lat"], sess[-1]["lon"], sess[i1]["lat"], sess[i1]["lon"]) <= 2.5
                    and (sess[-1]["t"] - sess[i1]["t"]).total_seconds() <= 10.0
                ):
                    i1 = len(sess) - 1
            p0, p1 = sess[i0], sess[i1]
            dur = (p1["t"] - p0["t"]).total_seconds()
            length = haversine(p0["lat"], p0["lon"], p1["lat"], p1["lon"])
            ts = p0["t"] + timedelta(seconds=1.0) if (not starts_edge and dur > 4.0) else p0["t"]
            te = p1["t"] - timedelta(seconds=1.0) if (not ends_edge and dur > 4.0) else p1["t"]
            legs.append(
                {
                    "id": len(legs) + 1,
                    "seg": p0["seg"],
                    "start": ts,
                    "end": te,
                    "brg": lbrg,
                    "len": length,
                    "starts_edge": starts_edge,
                    "ends_edge": ends_edge,
                }
            )
    return legs


def read_photos_gps_time():
    photos = []
    for fn in sorted(os.listdir(IMG_DIR)):
        if not fn.lower().endswith((".jpg", ".jpeg", ".png")):
            continue
        p = os.path.join(IMG_DIR, fn)
        with Image.open(p) as im:
            ex = im.getexif()
            eifd = ex.get_ifd(0x8769) or {}
            gifd = ex.get_ifd(0x8825) or {}
            dto = str(eifd.get(36867) or ex.get(36867) or "").strip()
            t_gps = None
            if 29 in gifd and 7 in gifd:
                gd = str(gifd[29]).strip().strip("\x00")
                gt = gifd[7]
                t_gps = datetime.strptime(gd, "%Y:%m:%d") + timedelta(
                    hours=int(float(gt[0])), minutes=int(float(gt[1])), seconds=float(gt[2])
                )
        photos.append({"name": fn, "dto": dto, "t_gps": t_gps})
    photos.sort(key=lambda x: x["t_gps"] or datetime.min)
    return photos


def find_nearest_telemetry(telemetry, t_target):
    lo, hi = 0, len(telemetry) - 1
    while lo < hi:
        mid = (lo + hi) // 2
        if telemetry[mid]["t"] < t_target:
            lo = mid + 1
        else:
            hi = mid
    best = telemetry[lo]
    if lo > 0 and abs((telemetry[lo - 1]["t"] - t_target).total_seconds()) < abs((best["t"] - t_target).total_seconds()):
        best = telemetry[lo - 1]
    return best


def main():
    telemetry = load_blackbox()
    legs = build_legs(telemetry)
    photos = read_photos_gps_time()

    rows = []
    in_window_dts_ms = []
    edge_clamped_dts_ms = []
    err_at_dt_m = []
    err_500ms_m = []
    err_1000ms_m = []
    leg_counts = {l["id"]: 0 for l in legs}
    outside = []

    for idx, ph in enumerate(photos, 1):
        t = ph["t_gps"]
        if t is None:
            outside.append(ph["name"])
            continue
        matched_leg = None
        best_margin = 1e9
        for l in legs:
            if t < l["start"]:
                m = (l["start"] - t).total_seconds()
                allowed = 6.0 if l["starts_edge"] else 1.5
            elif t > l["end"]:
                m = (t - l["end"]).total_seconds()
                allowed = 6.0 if l["ends_edge"] else 1.5
            else:
                m = 0.0
                allowed = 0.0
            if m <= allowed and m < best_margin:
                best_margin = m
                matched_leg = l

        nb = find_nearest_telemetry(telemetry, t)
        dt_ms = (t - nb["t"]).total_seconds() * 1000.0
        abs_dt_ms = abs(dt_ms)
        spd = nb["spd"]
        e_dt = (abs_dt_ms / 1000.0) * spd
        e_500 = 0.5 * spd
        e_1000 = 1.0 * spd

        if matched_leg is None:
            status = "OUTSIDE_LEG"
            outside.append(ph["name"])
        else:
            leg_counts[matched_leg["id"]] += 1
            if best_margin == 0.0:
                status = "MATCHED_IN_LEG"
                in_window_dts_ms.append(abs_dt_ms)
            else:
                status = f"MATCHED_SESSION_EDGE ({best_margin:.1f}s)"
                edge_clamped_dts_ms.append(abs_dt_ms)
            err_at_dt_m.append(e_dt)
            err_500ms_m.append(e_500)
            err_1000ms_m.append(e_1000)

        rows.append(
            {
                "STT": idx,
                "TenAnh": ph["name"],
                "GoPro_DateTimeOriginal_VN": ph["dto"],
                "GoPro_GPSTimeStamp_UTC": t.strftime("%Y-%m-%dT%H:%M:%SZ"),
                "Leg_So": matched_leg["id"] if matched_leg else "",
                "Blackbox_Segment": f"Seg_{nb['seg']:02d}",
                "Telemetry_Seq": nb["seq"],
                "Telemetry_Time_UTC": nb["t"].strftime("%Y-%m-%dT%H:%M:%S.%f")[:-3] + "Z",
                "Lech_ThoiGian_ms": f"{dt_ms:+.1f}",
                "Lech_TuyetDoi_ms": f"{abs_dt_ms:.1f}",
                "TocDo_mps": f"{spd:.2f}",
                "SaiSo_Tai_dt_m": f"{e_dt:.3f}",
                "SaiSo_LamTron_500ms_m": f"{e_500:.3f}",
                "SaiSo_LamTron_1000ms_m": f"{e_1000:.3f}",
                "Telemetry_Lat": f"{nb['lat']:.7f}",
                "Telemetry_Lon": f"{nb['lon']:.7f}",
                "Heading_Deg": f"{nb['yaw']:.1f}" if nb["yaw"] is not None else "",
                "TrangThai": status,
            }
        )

    csv_path = os.path.join(OUT_DIR, "gpstimestamp_telemetry_mapping.csv")
    with open(csv_path, "w", newline="", encoding="utf-8-sig") as f:
        w = csv.DictWriter(f, fieldnames=list(rows[0].keys()))
        w.writeheader()
        w.writerows(rows)

    matched_total = len(photos) - len(outside)
    lines = []
    lines.append("=== KET QUA KIEM CHUNG GHEP ANH (GPSTimeStamp UTC) VOI BLACKBOX TELEMETRY ===")
    lines.append(f"Tong so anh: {len(photos)} | Khop vao 4 Leg: {matched_total}/{len(photos)} ({100.0*matched_total/len(photos):.1f}%) | Ngoai Leg: {len(outside)} {outside}")
    for l in legs:
        lines.append(f"  Leg #{l['id']} (Seg_{l['seg']:02d}): {leg_counts[l['id']]} anh | {l['start'].strftime('%H:%M:%S.%f')[:-3]} .. {l['end'].strftime('%H:%M:%S.%f')[:-3]}Z | len={l['len']:.1f}m | brg={l['brg']:.1f} deg")
    lines.append("")
    lines.append(f"Do lech thoi gian toi diem Telemetry gan nhat (trong khung bay thang, n={len(in_window_dts_ms)} anh):")
    lines.append(f"  Min    = {min(in_window_dts_ms):.1f} ms")
    lines.append(f"  Median = {statistics.median(in_window_dts_ms):.1f} ms")
    lines.append(f"  Mean   = {statistics.mean(in_window_dts_ms):.1f} ms")
    lines.append(f"  Max    = {max(in_window_dts_ms):.1f} ms")
    if edge_clamped_dts_ms:
        lines.append(f"  (Ngoai ra co {len(edge_clamped_dts_ms)} anh chup sau/truoc luc tat/mo Arm 0.3s..5.5s duoc giu lai o mep Leg)")
    lines.append("")
    lines.append("Quy doi sai so vi tri (met) theo toc do bay thuc te cua tung diem:")
    lines.append(f"  Tai dung do lech lay mau (dt_ms):     median = {statistics.median(err_at_dt_m):.3f} m | mean = {statistics.mean(err_at_dt_m):.3f} m")
    lines.append(f"  Cong them lam tron EXIF TB (500 ms):  median = {statistics.median(err_500ms_m):.3f} m | mean = {statistics.mean(err_500ms_m):.3f} m")
    lines.append(f"  Cong them lam tron EXIF Max (1000ms): median = {statistics.median(err_1000ms_m):.3f} m | mean = {statistics.mean(err_1000ms_m):.3f} m")
    lines.append("")
    lines.append("=== MAU 10 ANH DAU TIEN + CAC ANH DAU/CUOI HANG (h1/h2/h3) ===")
    lines.append(f"{'STT':>3} | {'TenAnh':15} | {'GPSTimeStamp UTC':20} | {'Leg':3} | {'Seq':4} | {'Telemetry Time UTC':24} | {'Lech(ms)':>8} | {'Spd':>5} | {'TrangThai'}")
    lines.append("-" * 115)
    shown = set()
    for r in rows[:10]:
        shown.add(r["STT"])
        lines.append(f"{r['STT']:>3} | {r['TenAnh']:15} | {r['GoPro_GPSTimeStamp_UTC']:20} | {str(r['Leg_So']):>3} | {r['Telemetry_Seq']:>4} | {r['Telemetry_Time_UTC']:24} | {r['Lech_ThoiGian_ms']:>8} | {r['TocDo_mps']:>5} | {r['TrangThai']}")
    lines.append("...")
    for r in rows:
        if r["TenAnh"].lower().startswith("h") and ("_" in r["TenAnh"] or "-" in r["TenAnh"]) and r["STT"] not in shown:
            lines.append(f"{r['STT']:>3} | {r['TenAnh']:15} | {r['GoPro_GPSTimeStamp_UTC']:20} | {str(r['Leg_So']):>3} | {r['Telemetry_Seq']:>4} | {r['Telemetry_Time_UTC']:24} | {r['Lech_ThoiGian_ms']:>8} | {r['TocDo_mps']:>5} | {r['TrangThai']}")

    txt_path = os.path.join(OUT_DIR, "ket_qua_kiem_chung_gpstimestamp.txt")
    with open(txt_path, "w", encoding="utf-8") as f:
        f.write("\n".join(lines) + "\n")

    print("\n".join(lines))
    print(f"\nSaved files:\n  - {csv_path}\n  - {txt_path}")


if __name__ == "__main__":
    main()
