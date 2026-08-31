from __future__ import annotations

import hmac
import os
import re
import time
from datetime import date, datetime, timedelta, timezone
from functools import wraps
from pathlib import Path

from flask import Blueprint, current_app, jsonify, redirect, render_template, request, send_file, session, url_for
from sqlalchemy import desc, func
from sqlalchemy.exc import IntegrityError

from . import db
from .models import AppSetting, AuditLog, DailyMeasurement, InspectionImage, NoteTemplate, ProcessMaster, StatusOption, User
from .services import (
    add_audit,
    dataframe_response,
    filtered_query,
    import_rows,
    measurement_dict,
    previous_period,
    rate,
    read_upload_rows,
    summarize,
    to_int,
    validate_measurement,
)

bp = Blueprint("main", __name__)
KST = timezone(timedelta(hours=9))


def current_user() -> User | None:
    uid = session.get("user_id")
    return User.query.get(uid) if uid else None


def login_required(fn):
    @wraps(fn)
    def wrapper(*args, **kwargs):
        if not current_user():
            if request.path.startswith("/api/"):
                return jsonify({"error": "로그인이 필요합니다"}), 401
            return redirect(url_for("main.login"))
        return fn(*args, **kwargs)

    return wrapper


def admin_required(fn):
    @wraps(fn)
    def wrapper(*args, **kwargs):
        user = current_user()
        if not user or user.role != "admin":
            return jsonify({"error": "관리자 권한이 필요합니다"}), 403
        return fn(*args, **kwargs)

    return wrapper


@bp.app_context_processor
def inject_user():
    return {"current_user": current_user(), "now_kst": lambda: datetime.now(KST)}


@bp.route("/login", methods=["GET", "POST"])
def login():
    if request.method == "POST":
        user = User.query.filter_by(username=request.form.get("username", ""), isActive=True).first()
        if user and user.check_password(request.form.get("password", "")):
            session.permanent = True
            session["user_id"] = user.id
            return redirect(url_for("main.index"))
        return render_template("login.html", error="아이디 또는 비밀번호가 올바르지 않습니다")
    return render_template("login.html")


@bp.route("/logout")
def logout():
    session.clear()
    return redirect(url_for("main.login"))


@bp.route("/")
@login_required
def index():
    last = db.session.query(func.max(DailyMeasurement.measurementDate), func.max(DailyMeasurement.updatedAt)).first()
    return render_template(
        "index.html",
        last_date=last[0].isoformat() if last and last[0] else "-",
        last_update=last[1].astimezone(KST).strftime("%Y-%m-%d %H:%M") if last and last[1] else "-",
    )


@bp.get("/api/options")
@login_required
def options():
    processes = ProcessMaster.query.order_by(ProcessMaster.product, ProcessMaster.line, ProcessMaster.processName).all()
    return jsonify(
        {
            "products": sorted({p.product for p in processes if p.product}),
            "lines": sorted({p.line for p in processes}),
            "types": sorted({p.type for p in processes}),
            "processes": [
                {"id": p.id, "product": p.product, "line": p.line, "type": p.type, "processName": p.processName, "status": p.status, "orbitVersion": p.orbitVersion, "diceRunner": p.diceRunner, "ipAddress": p.ipAddress, "pcInfo": p.pcInfo, "isActive": p.isActive}
                for p in processes
            ],
            "statuses": [s.name for s in StatusOption.query.filter_by(isActive=True).order_by(StatusOption.name).all()],
            "noteTemplates": [n.text for n in NoteTemplate.query.order_by(NoteTemplate.text).all()],
            "dataDates": [
                row[0].isoformat()
                for row in db.session.query(DailyMeasurement.measurementDate).distinct().order_by(DailyMeasurement.measurementDate).all()
            ],
            "settings": {s.key: s.value for s in AppSetting.query.all()},
        }
    )


@bp.get("/api/dashboard")
@login_required
def dashboard():
    summary = summarize(filtered_query(request.args))
    start = request.args.get("start")
    end = request.args.get("end")
    comparison = {}
    if start and end:
        ps, pe = previous_period(date.fromisoformat(start), date.fromisoformat(end))
        args = request.args.copy().to_dict(flat=False)
        args["start"] = ps.isoformat()
        args["end"] = pe.isoformat()
        prev = summarize(filtered_query(args))
        for key, val in summary.items():
            old = prev.get(key, 0)
            diff = round(val - old, 2)
            comparison[key] = {"previous": old, "diff": diff, "changeRate": 0 if old == 0 else round(diff / old * 100, 1)}
    return jsonify({"summary": summary, "comparison": comparison, "alerts": quality_alerts(request.args)})


def quality_alerts(args) -> list[dict]:
    return etc_consecutive_alerts(args) + etc_daily_increase_alerts(args) + stale_process_alerts(args)


def etc_consecutive_alerts(args) -> list[dict]:
    threshold = 0.5
    setting = AppSetting.query.get("etc_consecutive_threshold_count")
    try:
        consecutive_count = max(1, int(float(setting.value if setting else "3")))
    except (TypeError, ValueError):
        consecutive_count = 3
    rows = DailyMeasurement.query.join(ProcessMaster).order_by(ProcessMaster.product, ProcessMaster.line, ProcessMaster.processName, DailyMeasurement.measurementDate).all()
    alerts = []
    grouped: dict[int, list[DailyMeasurement]] = {}
    for row in rows:
        grouped.setdefault(row.processId, []).append(row)

    for process_rows in grouped.values():
        if len(process_rows) < consecutive_count:
            continue
        recent_rows = process_rows[-consecutive_count:]
        if not all(rate(item.etcCount, item.totalCount) >= threshold for item in recent_rows):
            continue
        blank_rows = [item for item in recent_rows if not (item.note or "").strip()]
        if not blank_rows:
            continue
        first = recent_rows[0]
        alerts.append(
            {
                "id": f"etc_streak:{first.processId}:{consecutive_count}:{','.join(item.measurementDate.isoformat() for item in recent_rows)}",
                "alertType": "etc_streak",
                "level": "warning",
                "title": f"분류실패% {threshold}% 이상 {consecutive_count}회 연속",
                "processId": first.processId,
                "type": first.process.type,
                "product": first.process.product,
                "line": first.process.line,
                "processName": first.process.processName,
                "status": first.process.status,
                "threshold": threshold,
                "requiredCount": consecutive_count,
                "streakDates": [item.measurementDate.isoformat() for item in recent_rows],
                "blankNoteDates": [item.measurementDate.isoformat() for item in blank_rows],
            }
        )
    return alerts


def etc_daily_increase_alerts(args) -> list[dict]:
    threshold = setting_float("etc_daily_increase_threshold", 0)
    if threshold <= 0:
        return []
    rows = DailyMeasurement.query.join(ProcessMaster).order_by(ProcessMaster.product, ProcessMaster.line, ProcessMaster.processName, DailyMeasurement.measurementDate).all()
    grouped: dict[int, list[DailyMeasurement]] = {}
    for row in rows:
        grouped.setdefault(row.processId, []).append(row)
    alerts = []
    for process_rows in grouped.values():
        if len(process_rows) < 2:
            continue
        previous, row = process_rows[-2], process_rows[-1]
        current_rate = rate(row.etcCount, row.totalCount)
        previous_rate = rate(previous.etcCount, previous.totalCount)
        diff = round(current_rate - previous_rate, 2)
        if diff >= threshold:
            alerts.append(
                {
                    "id": f"etc_spike:{row.processId}:{previous.measurementDate.isoformat()}:{row.measurementDate.isoformat()}:{threshold}",
                    "alertType": "etc_spike",
                    "level": "warning",
                    "title": f"분류실패% 하루 증가 +{threshold}% 이상",
                    "processId": row.processId,
                    "type": row.process.type,
                    "product": row.process.product,
                    "line": row.process.line,
                    "processName": row.process.processName,
                    "status": row.process.status,
                    "threshold": threshold,
                    "date": row.measurementDate.isoformat(),
                    "previousDate": previous.measurementDate.isoformat(),
                    "etcRate": current_rate,
                    "previousEtcRate": previous_rate,
                    "increase": diff,
                    "blankNoteDates": [row.measurementDate.isoformat()] if not (row.note or "").strip() else [],
                    "streakDates": [previous.measurementDate.isoformat(), row.measurementDate.isoformat()],
                }
            )
    return alerts


def stale_process_alerts(args) -> list[dict]:
    threshold_days = int(setting_float("missing_data_days_threshold", 0))
    if threshold_days <= 0:
        return []
    today = datetime.now(KST).date()
    query = ProcessMaster.query.filter_by(isActive=True)
    alerts = []
    for proc in query.order_by(ProcessMaster.product, ProcessMaster.line, ProcessMaster.processName).all():
        last = DailyMeasurement.query.filter_by(processId=proc.id).order_by(desc(DailyMeasurement.measurementDate)).first()
        days_since = None if not last else (today - last.measurementDate).days
        if last and days_since < threshold_days:
            continue
        last_date = last.measurementDate.isoformat() if last else "미입력"
        alerts.append(
            {
                "id": f"missing_data:{proc.id}:{last_date}:{threshold_days}",
                "alertType": "missing_data",
                "level": "notice",
                "title": f"데이터 미입력 {threshold_days}일 경과",
                "processId": proc.id,
                "type": proc.type,
                "product": proc.product,
                "line": proc.line,
                "processName": proc.processName,
                "status": proc.status,
                "thresholdDays": threshold_days,
                "lastInputDate": last_date,
                "daysSince": days_since,
                "blankNoteDates": [],
                "streakDates": [],
            }
        )
    return alerts


def setting_float(key: str, default: float) -> float:
    setting = AppSetting.query.get(key)
    try:
        return float(setting.value if setting else default)
    except (TypeError, ValueError):
        return default


@bp.get("/api/trends")
@login_required
def trends():
    rows = filtered_query(request.args).order_by(DailyMeasurement.measurementDate).all()
    by_date: dict[str, dict] = {}
    for row in rows:
        key = row.measurementDate.isoformat()
        item = by_date.setdefault(key, {"date": key, "totalCount": 0, "ngCount": 0, "etcCount": 0, "clusterValues": [], "notes": []})
        item["totalCount"] += row.totalCount
        item["ngCount"] += row.ngCount
        item["etcCount"] += row.etcCount
        item["clusterValues"].append(row.clusterCount)
        if row.note:
            item["notes"].append(row.note)
    data = []
    for item in by_date.values():
        total = item["totalCount"]
        data.append(
            {
                "date": item["date"],
                "totalCount": total,
                "ngCount": item["ngCount"],
                "ngRate": rate(item["ngCount"], total),
                "etcCount": item["etcCount"],
                "etcRate": rate(item["etcCount"], total),
                "clusterCount": round(sum(item["clusterValues"]) / len(item["clusterValues"]), 1) if item["clusterValues"] else 0,
                "note": ", ".join(sorted(set(item["notes"]))),
            }
        )
    return jsonify(data)


@bp.get("/api/process-hourly")
@login_required
def process_hourly():
    selected_date = request.args.get("date")
    if not selected_date:
        return jsonify([])
    process = selected_process(request.args)
    if not process:
        return jsonify([])
    measurement_date = date.fromisoformat(selected_date)
    row = DailyMeasurement.query.filter_by(processId=process.id, measurementDate=measurement_date).first()
    total, ng, etc = measurement_values(process, measurement_date, row)
    return jsonify(hourly_dummy_rows(process.id, measurement_date, total, ng, etc))


@bp.get("/api/process-daily")
@login_required
def process_daily():
    start = request.args.get("start")
    end = request.args.get("end")
    process = selected_process(request.args)
    if not start or not end or not process:
        return jsonify([])
    start_date = date.fromisoformat(start)
    end_date = date.fromisoformat(end)
    rows = DailyMeasurement.query.filter(
        DailyMeasurement.processId == process.id,
        DailyMeasurement.measurementDate >= start_date,
        DailyMeasurement.measurementDate <= end_date,
    ).all()
    measured = {row.measurementDate: row for row in rows}
    data = []
    current = start_date
    while current <= end_date:
        row = measured.get(current)
        total, ng, etc = measurement_values(process, current, row)
        data.append({
            "date": current.isoformat(),
            "totalCount": total,
            "ngCount": ng,
            "etcCount": etc,
            "isDummy": row is None,
        })
        current += timedelta(days=1)
    return jsonify(data)


def selected_process(args) -> ProcessMaster | None:
    process_name = args.get("process")
    if not process_name:
        return None
    query = ProcessMaster.query.filter_by(processName=process_name)
    for key, column in {"product": ProcessMaster.product, "line": ProcessMaster.line, "type": ProcessMaster.type}.items():
        value = args.get(key)
        if value:
            query = query.filter(column == value)
    return query.first()


def measurement_values(process: ProcessMaster, measurement_date: date, row: DailyMeasurement | None) -> tuple[int, int, int]:
    if row:
        return row.totalCount, row.ngCount, row.etcCount
    seed = process.id * 41 + measurement_date.toordinal()
    return 700 + seed % 1200, 5 + seed % 24, seed % 9


def hourly_dummy_rows(process_id: int, measurement_date: date, total_count: int, ng_count: int, etc_count: int) -> list[dict]:
    active_hours = list(range(7, 23))
    seed = process_id + measurement_date.toordinal()
    weights = [2 + (hour + seed) % 5 for hour in active_hours]

    def distribute(value: int, offset: int = 0) -> dict[int, int]:
        total_weight = sum(weights)
        values = [value * weight // total_weight for weight in weights]
        for index in range(value - sum(values)):
            values[(index + offset) % len(values)] += 1
        return dict(zip(active_hours, values))

    totals = distribute(total_count)
    ngs = distribute(ng_count, 3)
    etcs = distribute(etc_count, 7)
    return [
        {
            "time": f"{hour:02d}:00",
            "totalCount": totals.get(hour, 0),
            "ngCount": ngs.get(hour, 0),
            "etcCount": etcs.get(hour, 0),
        }
        for hour in range(24)
    ]


NG_TYPE_FIELDS = [
    ("진성", "trueDefectCount"),
    ("미검", "missedInspectionCount"),
    ("과검", "overInspectionCount"),
    ("Cluster(Upper)", "clusterUpperCount"),
    ("Cluster(Lower(Near))", "clusterLowerNearCount"),
    ("Cluster(Lower(Far))", "clusterLowerFarCount"),
    ("Class", "classCount"),
]


@bp.get("/api/process-panels")
@login_required
def process_panels():
    process = selected_process(request.args)
    if not process:
        return jsonify({"equipment": [], "ngTypes": []})
    return jsonify({"equipment": equipment_status(process), "ngTypes": ng_type_top(process, request.args)})


def equipment_status(process: ProcessMaster) -> list[dict]:
    # ponytail: 설비 신호 수집 연동 전까지 결정적 더미. 수집기 붙으면 이 함수만 교체.
    seed = process.id * 17 + date.today().toordinal()
    items = [
        {"name": name, "level": "red" if (seed + index * 3) % 7 == 0 else "green"}
        for index, name in enumerate(["Driver", "Camera", "PLC", "Interlock"])
    ]
    minutes = (seed * 13) % 95
    level = "green" if minutes < 10 else "orange" if minutes < 70 else "red"
    items.append({"name": "Agent 시그널", "level": level, "detail": f"마지막 수신 : {minutes}분 전"})
    return items


def ng_type_top(process: ProcessMaster, args) -> list[dict]:
    scope = args.get("scope") or "period"
    selected = args.get("date")
    query = DailyMeasurement.query.filter_by(processId=process.id)
    if scope == "period":
        if args.get("start"):
            query = query.filter(DailyMeasurement.measurementDate >= date.fromisoformat(args["start"]))
        if args.get("end"):
            query = query.filter(DailyMeasurement.measurementDate <= date.fromisoformat(args["end"]))
    elif selected:
        query = query.filter(DailyMeasurement.measurementDate == date.fromisoformat(selected))
    else:
        return []
    rows = query.all()
    counts = {label: sum(getattr(row, field) for row in rows) for label, field in NG_TYPE_FIELDS}
    if sum(counts.values()) == 0:
        counts = ng_type_dummy(process, rows, selected)
    if scope == "hour":
        share = hour_ng_share(process, selected, args.get("hour"))
        counts = {label: round(value * share) for label, value in counts.items()}
    total = sum(counts.values())
    top = sorted(counts.items(), key=lambda item: -item[1])[:5]
    return [{"name": label, "count": value, "rate": rate(value, total)} for label, value in top if value > 0]


def ng_type_dummy(process: ProcessMaster, rows: list[DailyMeasurement], selected: str | None) -> dict[str, int]:
    # ponytail: 보관용 유형 컬럼이 비어 있을 때만 NG 총량을 결정적 비율로 쪼갠 더미.
    ng = sum(row.ngCount for row in rows)
    ordinal = date.fromisoformat(selected).toordinal() if selected else 0
    if not ng and selected:
        ng = measurement_values(process, date.fromisoformat(selected), None)[1]
    weights = [3 + (process.id * 29 + ordinal + index * 5) % 9 for index in range(len(NG_TYPE_FIELDS))]
    total_weight = sum(weights)
    return {label: ng * weight // total_weight for (label, _), weight in zip(NG_TYPE_FIELDS, weights)}


def hour_ng_share(process: ProcessMaster, selected: str | None, hour: str | None) -> float:
    if not selected or not hour:
        return 0
    measurement_date = date.fromisoformat(selected)
    row = DailyMeasurement.query.filter_by(processId=process.id, measurementDate=measurement_date).first()
    hourly = hourly_dummy_rows(process.id, measurement_date, *measurement_values(process, measurement_date, row))
    day_ng = sum(item["ngCount"] for item in hourly) or 1
    match = next((item for item in hourly if item["time"] == hour), None)
    return match["ngCount"] / day_ng if match else 0


INSPECTION_MODELS = ["4 Way", "1 Way"]
INSPECTION_NG_CLASSES = ["진성", "미검", "과검", "Cluster(Upper)", "Cluster(Lower(Near))", "Cluster(Lower(Far))", "Class"]
INSPECTION_RESULTS = ["OK", "NG", "미검사", "기타"]


@bp.get("/api/inspection-records")
@login_required
def inspection_records():
    empty = {"summary": {name: 0 for name in [*INSPECTION_RESULTS, "total"]}, "models": [], "hourly": [], "records": []}
    process = selected_process(request.args)
    if not process:
        return jsonify(empty)
    try:
        start = date.fromisoformat(request.args["start"])
        end = date.fromisoformat(request.args["end"])
    except (KeyError, ValueError):
        return jsonify(empty)
    records = []
    current = start
    while current <= end and len(records) < 600:
        records.extend(inspection_dummy_day(process, current))
        current += timedelta(days=1)
    for key, field in {"result": "result", "model": "model", "class": "classCluster"}.items():
        wanted = request.args.get(key)
        if wanted:
            records = [item for item in records if item[field] == wanted]
    summary = {name: sum(1 for item in records if item["result"] == name) for name in INSPECTION_RESULTS}
    summary["total"] = len(records)
    models = []
    for model in INSPECTION_MODELS:
        subset = [item for item in records if item["model"] == model]
        for result in INSPECTION_RESULTS:
            count = sum(1 for item in subset if item["result"] == result)
            if count:
                models.append({"model": model, "result": result, "count": count, "rate": rate(count, len(subset))})
    hourly = {f"{hour:02d}:00": {"time": f"{hour:02d}:00", "totalCount": 0, "ngCount": 0} for hour in range(24)}
    for item in records:
        slot = hourly[item["time"][:2] + ":00"]
        slot["totalCount"] += 1
        slot["ngCount"] += item["result"] == "NG"
    return jsonify({"summary": summary, "models": models, "hourly": list(hourly.values()), "records": records})


SERIAL_RE = re.compile(r"^[A-Za-z0-9_-]{1,64}$")
IMAGE_FRAMES = 4


def agent_api_key() -> str:
    return os.getenv("AGENT_API_KEY", "change-me-agent-key")


def image_path(serial: str, frame: int) -> Path:
    return Path(current_app.instance_path) / "inspection_images" / serial[:3] / f"{serial}_{frame}.jpg"


def serial_images(serial: str) -> dict[str, str]:
    rows = InspectionImage.query.filter_by(serial=serial).all()
    return {str(row.frame): url_for("main.inspection_image", serial=serial, frame=row.frame) for row in rows}


@bp.post("/api/agent/images/<serial>/<int:frame>")
def upload_inspection_image(serial: str, frame: int):
    """현장 Agent가 JPEG 바이트를 그대로 본문에 담아 올린다. multipart 파싱 비용 제거."""
    if not hmac.compare_digest(request.headers.get("X-Api-Key", ""), agent_api_key()):
        return jsonify({"error": "API 키가 올바르지 않습니다"}), 401
    if not SERIAL_RE.match(serial) or not 0 <= frame < IMAGE_FRAMES:
        return jsonify({"error": "serial 또는 frame이 올바르지 않습니다"}), 400
    body = request.get_data()
    started = time.perf_counter()  # 본문 수신 대기는 제외하고 서버 처리시간만 잰다
    if not body.startswith(b"\xff\xd8"):
        return jsonify({"error": "JPEG 본문이 아닙니다"}), 400

    target = image_path(serial, frame)
    target.parent.mkdir(parents=True, exist_ok=True)
    tmp = target.with_suffix(".part")
    tmp.write_bytes(body)
    tmp.replace(target)

    row = InspectionImage.query.filter_by(serial=serial, frame=frame).first() or InspectionImage(serial=serial, frame=frame)
    row.machineId = request.headers.get("X-Machine-Id", "")[:100]
    row.path = str(target.relative_to(current_app.instance_path))
    row.width = header_int(request.headers.get("X-Width"))
    row.height = header_int(request.headers.get("X-Height"))
    row.byteSize = len(body)
    row.scaleLabel = request.headers.get("X-Scale", "")[:20]
    row.capturedAt = parse_iso(request.headers.get("X-Captured-At"))
    row.receivedAt = datetime.now(timezone.utc)
    db.session.add(row)
    db.session.commit()
    return jsonify({"saved": True, "bytes": len(body), "serverMs": round((time.perf_counter() - started) * 1000, 2)})


@bp.get("/api/inspection-images/<serial>/<int:frame>.jpg")
@login_required
def inspection_image(serial: str, frame: int):
    if not SERIAL_RE.match(serial):
        return jsonify({"error": "serial이 올바르지 않습니다"}), 400
    target = image_path(serial, frame)
    if not target.exists():
        return jsonify({"error": "이미지가 없습니다"}), 404
    # serial+frame 조합은 불변이라 길게 캐시한다. 재전송돼도 mtime/ETag가 바뀌어 304가 풀린다.
    return send_file(target, mimetype="image/jpeg", conditional=True, max_age=86400)


def header_int(value: str | None) -> int:
    return int(value) if value and value.isdigit() else 0


def parse_iso(value: str | None) -> datetime | None:
    try:
        return datetime.fromisoformat(value) if value else None
    except ValueError:
        return None


@bp.get("/api/inspection-records/<serial>")
@login_required
def inspection_record_detail(serial: str):
    # ponytail: 실제 세트 이미지/영상/토크 수집 붙기 전까지 결정적 더미. 수집 붙으면 이 함수만 교체.
    seed = sum(ord(char) for char in serial)
    target = 12.0
    count = 4 + seed % 3
    points = []
    for index in range(count):
        ng = (seed + index * 7) % 5 == 0
        points.append({
            "index": index + 1,
            "frame": index % 4,
            "x": 25 + (seed + index * 11) % 50,
            "y": 25 + (seed + index * 23) % 50,
            "ng": ng,
            "matchRate": 60 + (seed + index * 17) % 40,
            "confidence": 80 + (seed + index * 29) % 20,
            "targetTorque": target,
            "videoUrl": None,
            "torque": point_torque_dummy(seed + index * 101, target, ng),
        })
    return jsonify({"serial": serial, "targetTorque": target, "points": points, "images": serial_images(serial)})


def point_torque_dummy(seed: int, target: float, ng: bool) -> list[float]:
    peak = target * (0.72 if ng else 1.0)
    values = []
    for step in range(120):
        ramp = min(1.0, step / 55)
        noise = ((seed + step * 13) % 17 - 8) / 100
        values.append(round(peak * ramp + noise * (1.4 if step > 55 else 0.5), 3))
    return values


def inspection_dummy_day(process: ProcessMaster, day: date) -> list[dict]:
    # ponytail: Serial 단위 이력이 DB에 없어 집계값을 결정적으로 쪼갠 더미.
    row = DailyMeasurement.query.filter_by(processId=process.id, measurementDate=day).first()
    total, ng, etc = measurement_values(process, day, row)
    count = min(total, 24)
    if count <= 0:
        return []
    # ponytail: 샘플 24건이라 실비율대로면 NG가 0건이 된다. 있으면 최소 1건은 보이게 한다.
    ng_slots = min(count, max(1, round(count * ng / total))) if total and ng else 0
    etc_slots = min(count - ng_slots, max(1, round(count * etc / total))) if total and etc else 0
    records = []
    for index in range(count):
        seed = process.id * 7919 + day.toordinal() * 31 + index
        if index < ng_slots:
            result = "NG"
            cls = INSPECTION_NG_CLASSES[seed % len(INSPECTION_NG_CLASSES)]
        elif index < ng_slots + etc_slots:
            result, cls = "기타", "분류실패"
        elif seed % 47 == 0:
            result, cls = "미검사", "-"
        else:
            result, cls = "OK", "OK"
        minute = seed % 60
        records.append({
            "date": day.isoformat(),
            "time": f"{7 + index * 15 // 24:02d}:{minute:02d}:{seed // 7 % 60:02d}",
            "serial": f"1PW{(process.id * 1000000 + day.toordinal() * 100 + index) % 10**10:010d}",
            "model": INSPECTION_MODELS[seed % len(INSPECTION_MODELS)],
            "result": result,
            "classCluster": cls,
        })
    return records


@bp.get("/api/compare/process")
@login_required
def compare_process():
    rows = filtered_query(request.args).all()
    grouped: dict[int, dict] = {}
    for row in rows:
        item = grouped.setdefault(row.processId, {"processId": row.processId, "product": row.process.product, "line": row.process.line, "type": row.process.type, "processName": row.process.processName, "totalCount": 0, "ngCount": 0, "etcCount": 0, "clusters": []})
        item["totalCount"] += row.totalCount
        item["ngCount"] += row.ngCount
        item["etcCount"] += row.etcCount
        item["clusters"].append(row.clusterCount)
    data = []
    for item in grouped.values():
        total = item["totalCount"]
        item["ngRate"] = rate(item["ngCount"], total)
        item["etcRate"] = rate(item["etcCount"], total)
        item["clusterCount"] = round(sum(item["clusters"]) / len(item["clusters"]), 1) if item["clusters"] else 0
        item.pop("clusters")
        data.append(item)
    return jsonify(sorted(data, key=lambda x: x["ngRate"], reverse=True))


@bp.get("/api/compare/line")
@login_required
def compare_line():
    rows = filtered_query(request.args).all()
    grouped: dict[str, dict] = {}
    for row in rows:
        item = grouped.setdefault(row.process.line, {"line": row.process.line, "totalCount": 0, "ngCount": 0, "etcCount": 0})
        item["totalCount"] += row.totalCount
        item["ngCount"] += row.ngCount
        item["etcCount"] += row.etcCount
    for item in grouped.values():
        item["ngRate"] = rate(item["ngCount"], item["totalCount"])
        item["etcRate"] = rate(item["etcCount"], item["totalCount"])
    return jsonify(list(grouped.values()))


@bp.get("/api/measurements")
@login_required
def measurements():
    rows = filtered_query(request.args).order_by(desc(DailyMeasurement.measurementDate), ProcessMaster.line).all()
    return jsonify([measurement_dict(row) for row in rows])


@bp.post("/api/measurements")
@login_required
@admin_required
def create_measurement():
    user = current_user()
    data = request.json or {}
    total = to_int(data.get("totalCount"), "총체결")
    ng = to_int(data.get("ngCount"), "NG")
    etc = to_int(data.get("etcCount"), "분류실패")
    validate_measurement(total, ng, etc)
    proc = ProcessMaster.query.get_or_404(data.get("processId"))
    measurement_date = date.fromisoformat(data["measurementDate"])
    if DailyMeasurement.query.filter_by(processId=proc.id, measurementDate=measurement_date).first():
        return jsonify({"error": "동일 공정과 동일 날짜의 데이터가 이미 있습니다", "duplicate": True}), 409
    item = DailyMeasurement(
        processId=proc.id,
        measurementDate=measurement_date,
        totalCount=total,
        ngCount=ng,
        etcCount=etc,
        clusterCount=to_int(data.get("clusterCount"), "Cluster"),
        note=data.get("note", ""),
        createdBy=user.id,
        updatedBy=user.id,
    )
    apply_extra_counts(item, data)
    db.session.add(item)
    try:
        db.session.flush()
        add_audit(user, "생성", "DailyMeasurement", item.id, None, measurement_dict(item))
        db.session.commit()
    except IntegrityError:
        db.session.rollback()
        return jsonify({"error": "동일 공정과 동일 날짜의 데이터가 이미 있습니다", "duplicate": True}), 409
    return jsonify(measurement_dict(item)), 201


@bp.put("/api/measurements/<int:item_id>")
@login_required
@admin_required
def update_measurement(item_id: int):
    user = current_user()
    item = DailyMeasurement.query.get_or_404(item_id)
    before = measurement_dict(item)
    data = request.json or {}
    total = to_int(data.get("totalCount", item.totalCount), "총체결")
    ng = to_int(data.get("ngCount", item.ngCount), "NG")
    etc = to_int(data.get("etcCount", item.etcCount), "분류실패")
    validate_measurement(total, ng, etc)
    item.totalCount = total
    item.ngCount = ng
    item.etcCount = etc
    item.clusterCount = to_int(data.get("clusterCount", item.clusterCount), "Cluster")
    item.note = data.get("note", item.note)
    item.updatedBy = user.id
    apply_extra_counts(item, data)
    add_audit(user, "수정", "DailyMeasurement", item.id, before, measurement_dict(item))
    db.session.commit()
    return jsonify(measurement_dict(item))


@bp.delete("/api/measurements/<int:item_id>")
@login_required
@admin_required
def delete_measurement(item_id: int):
    user = current_user()
    item = DailyMeasurement.query.get_or_404(item_id)
    before = measurement_dict(item)
    add_audit(user, "삭제", "DailyMeasurement", item.id, before, None)
    db.session.delete(item)
    db.session.commit()
    return jsonify({"ok": True})


@bp.post("/api/bulk-measurements")
@login_required
@admin_required
def bulk_measurements():
    return jsonify(save_bulk_rows((request.json or {}).get("rows", [])))


@bp.post("/api/bulk-text")
@login_required
@admin_required
def bulk_text():
    data = request.json or {}
    try:
        process_id = int(data.get("processId"))
    except (TypeError, ValueError):
        return jsonify({"error": "공정을 선택하세요"}), 400
    if not ProcessMaster.query.get(process_id):
        return jsonify({"error": "공정을 선택하세요"}), 400
    return jsonify(save_bulk_rows(parse_bulk_text(data.get("text", ""), process_id)))


def save_bulk_rows(rows: list[dict]) -> dict:
    user = current_user()
    created = updated = failed = 0
    errors = []
    for row in rows:
        try:
            proc = ProcessMaster.query.get(row.get("processId"))
            if not proc:
                raise ValueError("공정이 없습니다")
            total = to_int(row.get("totalCount"), "총체결")
            ng = to_int(row.get("ngCount"), "NG")
            etc = to_int(row.get("etcCount"), "분류실패")
            validate_measurement(total, ng, etc)
            measurement_date = date.fromisoformat(row["measurementDate"])
            item = DailyMeasurement.query.filter_by(processId=proc.id, measurementDate=measurement_date).first()
            if item:
                item.totalCount = total
                item.ngCount = ng
                item.etcCount = etc
                item.clusterCount = to_int(row.get("clusterCount"), "Cluster")
                item.note = row.get("note", "")
                item.updatedBy = user.id
                apply_extra_counts(item, row)
                updated += 1
            else:
                item = DailyMeasurement(
                    processId=proc.id,
                    measurementDate=measurement_date,
                    totalCount=total,
                    ngCount=ng,
                    etcCount=etc,
                    clusterCount=to_int(row.get("clusterCount"), "Cluster"),
                    note=row.get("note", ""),
                    createdBy=user.id,
                    updatedBy=user.id,
                )
                apply_extra_counts(item, row)
                db.session.add(item)
                created += 1
        except Exception as exc:
            failed += 1
            errors.append({"row": row, "reason": str(exc)})
    add_audit(user, "생성", "BulkMeasurement", None, None, {"created": created, "updated": updated, "failed": failed})
    db.session.commit()
    return {"created": created, "updated": updated, "failed": failed, "errors": errors}


def parse_bulk_text(text: str, process_id: int) -> list[dict]:
    lines = [line.rstrip("\r") for line in text.splitlines() if line.strip()]
    if not lines:
        raise ValueError("붙여넣은 데이터가 없습니다")
    matrix = [split_bulk_line(line) for line in lines]
    date_columns = [(idx, normalize_bulk_date(cell)) for idx, cell in enumerate(matrix[0]) if normalize_bulk_date(cell)]
    if not date_columns:
        raise ValueError("첫 행에서 날짜를 찾지 못했습니다")
    first_date_index = date_columns[0][0]
    dates = [date_value for _, date_value in date_columns]
    rows = [{"processId": process_id, "measurementDate": d} for d in dates]
    mapping = {
        "총체결": "totalCount",
        "총 체결": "totalCount",
        "NG": "ngCount",
        "진성": "trueDefectCount",
        "미검": "missedInspectionCount",
        "과검": "overInspectionCount",
        "Cluster": "clusterCount",
        "Cluster(Upper)": "clusterUpperCount",
        "Cluster(Lower(Near))": "clusterLowerNearCount",
        "Cluster(Lower(Far))": "clusterLowerFarCount",
        "Class": "classCount",
        "ETC": "etcCount",
        "Etc": "etcCount",
        "분류실패": "etcCount",
        "비고": "note",
    }
    for parts in matrix[1:]:
        label, label_width = split_bulk_label(parts, mapping)
        field = mapping.get(label)
        if not field:
            continue
        for row_index, (date_index, _) in enumerate(date_columns):
            value_index = date_index if first_date_index > 0 else date_index + label_width
            rows[row_index][field] = parts[value_index] if value_index < len(parts) else ""
    for row in rows:
        has_split_cluster = any(key in row for key in ["clusterUpperCount", "clusterLowerNearCount", "clusterLowerFarCount"])
        upper = to_int(row.get("clusterUpperCount", 0), "Cluster(Upper)")
        near = to_int(row.get("clusterLowerNearCount", 0), "Cluster(Lower(Near))")
        far = to_int(row.get("clusterLowerFarCount", 0), "Cluster(Lower(Far))")
        row["clusterCount"] = upper + near + far if has_split_cluster else row.get("clusterCount", 0)
        row.setdefault("totalCount", 0)
        row.setdefault("ngCount", 0)
        row.setdefault("etcCount", 0)
        row.setdefault("note", "")
    return rows


def split_bulk_line(line: str) -> list[str]:
    if "\t" in line:
        return [cell.strip() for cell in line.split("\t")]
    return line.split()


def split_bulk_label(parts: list[str], mapping: dict[str, str]) -> tuple[str, int]:
    if len(parts) >= 2:
        two_word_label = f"{parts[0]} {parts[1]}"
        if two_word_label in mapping:
            return two_word_label, 2
    return parts[0], 1


def looks_like_date(value: str) -> bool:
    return normalize_bulk_date(value) is not None


def normalize_bulk_date(value: str) -> str | None:
    value = str(value or "").strip()
    try:
        return date.fromisoformat(value).isoformat()
    except ValueError:
        pass
    if len(value) == 5 and value[2] == "-":
        try:
            month, day = [int(part) for part in value.split("-")]
            parsed = date(datetime.now(KST).year, month, day)
            return parsed.isoformat()
        except (TypeError, ValueError):
            return None
    return None


def apply_extra_counts(item: DailyMeasurement, data: dict) -> None:
    for field, label in {
        "trueDefectCount": "진성",
        "missedInspectionCount": "미검",
        "overInspectionCount": "과검",
        "clusterUpperCount": "Cluster(Upper)",
        "clusterLowerNearCount": "Cluster(Lower(Near))",
        "clusterLowerFarCount": "Cluster(Lower(Far))",
        "classCount": "Class",
    }.items():
        if field in data:
            setattr(item, field, to_int(data.get(field), label))


@bp.get("/api/processes")
@login_required
def processes():
    return jsonify([{"id": p.id, "product": p.product, "line": p.line, "type": p.type, "processName": p.processName, "status": p.status, "orbitVersion": p.orbitVersion, "diceRunner": p.diceRunner, "ipAddress": p.ipAddress, "pcInfo": p.pcInfo, "isActive": p.isActive} for p in ProcessMaster.query.order_by(ProcessMaster.product, ProcessMaster.line, ProcessMaster.processName).all()])


@bp.post("/api/processes")
@login_required
@admin_required
def create_process():
    data = request.json or {}
    product = (data.get("product") or data.get("type") or "").strip()
    proc = ProcessMaster(product=product, line=data["line"].strip(), type=data["type"].strip(), processName=data["processName"].strip(), status=(data.get("status") or "").strip(), orbitVersion=(data.get("orbitVersion") or "").strip(), diceRunner=(data.get("diceRunner") or "").strip(), ipAddress=(data.get("ipAddress") or "").strip(), pcInfo=(data.get("pcInfo") or "").strip())
    db.session.add(proc)
    db.session.flush()
    add_audit(current_user(), "생성", "ProcessMaster", proc.id, None, data)
    db.session.commit()
    return jsonify({"id": proc.id}), 201


@bp.put("/api/processes/<int:proc_id>")
@login_required
@admin_required
def update_process(proc_id: int):
    proc = ProcessMaster.query.get_or_404(proc_id)
    before = {"product": proc.product, "line": proc.line, "type": proc.type, "processName": proc.processName, "status": proc.status, "orbitVersion": proc.orbitVersion, "diceRunner": proc.diceRunner, "ipAddress": proc.ipAddress, "pcInfo": proc.pcInfo, "isActive": proc.isActive}
    data = request.json or {}
    for attr in ["product", "line", "type", "processName", "status", "orbitVersion", "diceRunner", "ipAddress", "pcInfo", "isActive"]:
        if attr in data:
            setattr(proc, attr, data[attr])
    add_audit(current_user(), "수정", "ProcessMaster", proc.id, before, data)
    db.session.commit()
    return jsonify({"ok": True})


@bp.delete("/api/processes/<int:proc_id>")
@login_required
@admin_required
def delete_process(proc_id: int):
    proc = ProcessMaster.query.get_or_404(proc_id)
    before = {"product": proc.product, "line": proc.line, "type": proc.type, "processName": proc.processName, "status": proc.status, "isActive": proc.isActive}
    measurements = DailyMeasurement.query.filter_by(processId=proc.id).all()
    has_data = len(measurements) > 0
    if has_data and proc.isActive:
        proc.isActive = False
        add_audit(current_user(), "삭제", "ProcessMaster", proc.id, before, {"isActive": False, "mode": "deactivate"})
        db.session.commit()
        return jsonify({"ok": True, "mode": "deactivated"})
    if has_data:
        deleted_measurements = len(measurements)
        for measurement in measurements:
            add_audit(current_user(), "삭제", "DailyMeasurement", measurement.id, measurement_dict(measurement), None)
            db.session.delete(measurement)
        add_audit(current_user(), "삭제", "ProcessMaster", proc.id, before, {"mode": "deleted_with_measurements", "deletedMeasurements": deleted_measurements})
        db.session.delete(proc)
        db.session.commit()
        return jsonify({"ok": True, "mode": "deleted", "deletedMeasurements": deleted_measurements})
    add_audit(current_user(), "삭제", "ProcessMaster", proc.id, before, None)
    db.session.delete(proc)
    db.session.commit()
    return jsonify({"ok": True, "mode": "deleted"})


@bp.get("/api/users")
@login_required
@admin_required
def users():
    return jsonify([{"id": u.id, "username": u.username, "name": u.name, "role": u.role, "isActive": u.isActive} for u in User.query.order_by(User.username).all()])


@bp.post("/api/users")
@login_required
@admin_required
def create_user():
    data = request.json or {}
    user = User(username=data["username"], name=data.get("name") or data["username"], role=data.get("role", "viewer"), isActive=True)
    user.set_password(data["password"])
    db.session.add(user)
    db.session.commit()
    return jsonify({"id": user.id}), 201


@bp.put("/api/users/<int:user_id>")
@login_required
@admin_required
def update_user(user_id: int):
    user = User.query.get_or_404(user_id)
    data = request.json or {}
    for attr in ["name", "role", "isActive"]:
        if attr in data:
            setattr(user, attr, data[attr])
    if data.get("password"):
        user.set_password(data["password"])
    db.session.commit()
    return jsonify({"ok": True})


@bp.post("/api/import")
@login_required
@admin_required
def import_file():
    file = request.files["file"]
    mode = request.form.get("duplicateMode", "overwrite")
    return jsonify(import_rows(read_upload_rows(file), mode, current_user()))


@bp.get("/api/export")
@login_required
def export_data():
    rows = [measurement_dict(r) for r in filtered_query(request.args).order_by(DailyMeasurement.measurementDate).all()]
    fmt = request.args.get("format", "xlsx")
    return dataframe_response(rows, "quality_measurements", "xlsx" if fmt == "xlsx" else "csv")


@bp.get("/api/audit-logs")
@login_required
@admin_required
def audit_logs():
    rows = AuditLog.query.order_by(desc(AuditLog.actionAt)).limit(500).all()
    return jsonify([{"id": r.id, "actionAt": r.actionAt.astimezone(KST).strftime("%Y-%m-%d %H:%M:%S"), "username": r.username, "actionType": r.actionType, "targetType": r.targetType, "targetId": r.targetId, "beforeValue": r.beforeValue, "afterValue": r.afterValue} for r in rows])


@bp.get("/api/missing")
@login_required
def missing():
    start = date.fromisoformat(request.args.get("start", date.today().isoformat()))
    end = date.fromisoformat(request.args.get("end", date.today().isoformat()))
    dates = [start + timedelta(days=i) for i in range((end - start).days + 1)]
    rows = []
    for proc in ProcessMaster.query.filter_by(isActive=True).all():
        existing = {m.measurementDate for m in DailyMeasurement.query.filter(DailyMeasurement.processId == proc.id, DailyMeasurement.measurementDate.between(start, end)).all()}
        missed = [d for d in dates if d not in existing]
        last = DailyMeasurement.query.filter_by(processId=proc.id).order_by(desc(DailyMeasurement.measurementDate)).first()
        if missed:
            rows.append({"processId": proc.id, "product": proc.product, "line": proc.line, "type": proc.type, "processName": proc.processName, "missingCount": len(missed), "lastInputDate": last.measurementDate.isoformat() if last else "-", "missingDates": [d.isoformat() for d in missed]})
    return jsonify(rows)


@bp.post("/api/settings")
@login_required
@admin_required
def update_settings():
    for key, value in (request.json or {}).items():
        setting = AppSetting.query.get(key) or AppSetting(key=key)
        setting.value = str(value)
        db.session.add(setting)
    db.session.commit()
    return jsonify({"ok": True})
