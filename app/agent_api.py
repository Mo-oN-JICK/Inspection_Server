"""현장 설비 PC의 Agent가 호출하는 엔드포인트.

사람이 쓰는 화면(routes.py)과 분리해 둔다. 인증 방식이 다르고(세션 대신 API 키),
바뀌는 이유도 다르기 때문이다.

InspectionAgent는 snake_case JSON과 ``X-API-Key`` 헤더를 쓴다. 그 계약을 그대로
받아 주므로 Agent 쪽은 ``server_url``만 이 서버로 바꾸면 된다.
"""

from __future__ import annotations

import hmac
import json
import os
import re
import time
import uuid
from datetime import datetime, timezone
from functools import wraps
from pathlib import Path

from flask import Blueprint, current_app, jsonify, request, send_file, url_for

from . import db
from .models import AgentReport, AgentRequest, InspectionImage, Machine

bp = Blueprint("agent", __name__)

SERIAL_RE = re.compile(r"^[A-Za-z0-9_-]{1,64}$")
MACHINE_RE = re.compile(r"^[^_\s]+_[^_\s]+$")
IMAGE_FRAMES = 4


# --------------------------------------------------------------------------- 공통


def agent_api_key() -> str:
    return os.getenv("AGENT_API_KEY", "change-me-agent-key")


def require_api_key(fn):
    @wraps(fn)
    def wrapper(*args, **kwargs):
        supplied = request.headers.get("X-API-Key", "")
        if not supplied or not hmac.compare_digest(supplied, agent_api_key()):
            return jsonify({"status": "error", "saved": False, "message": "API 키가 올바르지 않습니다"}), 401
        return fn(*args, **kwargs)

    return wrapper


def parse_iso(value) -> datetime | None:
    if not isinstance(value, str) or not value:
        return None
    try:
        return datetime.fromisoformat(value.replace("Z", "+00:00"))
    except ValueError:
        return None


def touch_machine(machine_id: str) -> bool:
    """설비를 본 시각을 갱신하고 등록 여부를 돌려준다.

    처음 보는 설비도 행을 만들어 둔다. 리포트를 버리면 현장에서 왜 안 들어오는지
    알 길이 없어서, 받아 두고 미등록으로 표시만 한다.
    """
    machine = db.session.get(Machine, machine_id)
    if machine is None:
        machine = Machine(machineId=machine_id, displayName="", isRegistered=False)
        db.session.add(machine)
    machine.lastSeenAt = datetime.now(timezone.utc)
    return machine.isRegistered


def save_report(report_type: str, occurred_at_key: str) -> tuple:
    payload = request.get_json(silent=True)
    if not isinstance(payload, dict):
        return jsonify({"status": "error", "saved": False, "message": "JSON 본문이 필요합니다"}), 400

    machine_id = str(payload.get("machine_id", ""))
    if not MACHINE_RE.match(machine_id) or len(machine_id) > 100:
        return jsonify({"status": "error", "saved": False, "message": "machine_id 형식은 LINE_PROCESS 입니다"}), 400

    occurred_at = parse_iso(payload.get(occurred_at_key))
    if occurred_at is None:
        return jsonify({"status": "error", "saved": False, "message": f"{occurred_at_key} 값이 필요합니다"}), 400

    registered = touch_machine(machine_id)
    # 같은 구간을 두 번 보내도 한 건으로 남는다. Agent가 재시도할 때 중복이 쌓이지 않는다.
    report = AgentReport.query.filter_by(reportType=report_type, machineId=machine_id, occurredAt=occurred_at).first()
    if report is None:
        report = AgentReport(reportType=report_type, machineId=machine_id, occurredAt=occurred_at)
        db.session.add(report)

    report.isRegistered = registered
    report.periodStart = parse_iso(payload.get("period_start"))
    report.model = str(payload.get("model"))[:200] if payload.get("model") else None
    report.classCountJson = json.dumps(payload.get("class_count"), ensure_ascii=False) if payload.get("class_count") is not None else None
    report.clusterJson = json.dumps(payload.get("cluster"), ensure_ascii=False) if payload.get("cluster") is not None else None
    report.rawPayloadJson = json.dumps(payload, ensure_ascii=False)
    report.receivedAt = datetime.now(timezone.utc)
    db.session.commit()

    return jsonify({
        "status": "success" if registered else "unregistered",
        "saved": True,
        "received_id": report.id,
    })


@bp.get("/healthz")
def healthz():
    """Agent 의 연결 확인용. 로그인도 API 키도 필요 없다."""
    return jsonify({"status": "ok"})


# --------------------------------------------------------------------------- 리포트 수집


@bp.post("/api/v1/reports/hourly")
@require_api_key
def ingest_hourly():
    return save_report("hourly", "period_end")


@bp.post("/api/v1/reports/model-changes")
@require_api_key
def ingest_model_change():
    return save_report("model_change", "change_time")


@bp.post("/api/v1/reports/snapshots")
@require_api_key
def ingest_snapshot():
    return save_report("snapshot", "snapshot_time")


# --------------------------------------------------------------------------- 서버 → Agent 요청


@bp.get("/api/v1/agent-requests")
@require_api_key
def poll_agent_requests():
    machine_id = request.args.get("machine_id", "")
    if not MACHINE_RE.match(machine_id):
        return jsonify([])
    pending = AgentRequest.query.filter_by(machineId=machine_id, status="pending").order_by(AgentRequest.createdAt).all()
    now = datetime.now(timezone.utc)
    for item in pending:
        item.lastPolledAt = now
    db.session.commit()
    return jsonify([
        {
            "id": item.id,
            "request_type": item.requestType,
            "payload": json.loads(item.payloadJson) if item.payloadJson else None,
            "created_at": item.createdAt.isoformat(),
        }
        for item in pending
    ])


@bp.post("/api/v1/agent-requests/<request_id>/ack")
@require_api_key
def acknowledge_agent_request(request_id: str):
    payload = request.get_json(silent=True) or {}
    item = db.session.get(AgentRequest, request_id)
    if item is None or item.machineId != payload.get("machine_id"):
        return jsonify({"status": "error", "saved": False, "message": "요청을 찾을 수 없습니다"}), 404
    item.status = "done"
    item.acknowledgedAt = datetime.now(timezone.utc)
    db.session.commit()
    return jsonify({"status": "success", "saved": True})


def create_agent_request(machine_id: str, request_type: str, payload: dict | None = None) -> AgentRequest:
    """화면이나 스크립트에서 설비에 일을 시킬 때 쓴다."""
    item = AgentRequest(
        id=str(uuid.uuid4()),
        machineId=machine_id,
        requestType=request_type,
        payloadJson=json.dumps(payload, ensure_ascii=False) if payload else None,
    )
    db.session.add(item)
    db.session.commit()
    return item


# --------------------------------------------------------------------------- 체결 이미지


def image_path(serial: str, frame: int) -> Path:
    return Path(current_app.instance_path) / "inspection_images" / serial[:3] / f"{serial}_{frame}.jpg"


def serial_images(serial: str) -> dict[str, str]:
    rows = InspectionImage.query.filter_by(serial=serial).all()
    return {str(row.frame): url_for("agent.inspection_image", serial=serial, frame=row.frame) for row in rows}


def header_int(value: str | None) -> int:
    return int(value) if value and value.isdigit() else 0


@bp.post("/api/agent/images/<serial>/<int:frame>")
@require_api_key
def upload_inspection_image(serial: str, frame: int):
    """JPEG 바이트를 본문에 그대로 받는다. multipart 파싱 비용을 없애려는 것이다."""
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
def inspection_image(serial: str, frame: int):
    from .routes import current_user

    if not current_user():
        return jsonify({"error": "로그인이 필요합니다"}), 401
    if not SERIAL_RE.match(serial):
        return jsonify({"error": "serial이 올바르지 않습니다"}), 400
    target = image_path(serial, frame)
    if not target.exists():
        return jsonify({"error": "이미지가 없습니다"}), 404
    # serial+frame 조합은 불변이라 길게 캐시한다. 재전송돼도 mtime/ETag가 바뀌어 304가 풀린다.
    return send_file(target, mimetype="image/jpeg", conditional=True, max_age=86400)
