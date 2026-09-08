from __future__ import annotations

import json
from datetime import date, datetime, timedelta

import pytest

from app import create_app, db
from app.models import AgentReport, AgentRequest, AppSetting, DailyMeasurement, InspectionImage, Machine, ProcessMaster, User
from app.services import import_rows, rate, validate_measurement


@pytest.fixture()
def app():
    app = create_app({"TESTING": True, "SQLALCHEMY_DATABASE_URI": "sqlite:///:memory:", "SECRET_KEY": "test", "SEED_SAMPLE_DATA": True})
    with app.app_context():
        yield app


@pytest.fixture()
def client(app):
    return app.test_client()


def login(client, username="admin", password="admin1234"):
    return client.post("/login", data={"username": username, "password": password}, follow_redirects=True)


def test_rate_calculation():
    assert rate(15, 1013) == 1.48
    assert rate(2, 5580) == 0.04
    assert rate(3, 0) == 0


def test_sample_data_is_opt_in():
    created = create_app({"TESTING": True, "SQLALCHEMY_DATABASE_URI": "sqlite:///:memory:", "SECRET_KEY": "test-no-sample"})
    with created.app_context():
        assert ProcessMaster.query.filter_by(processName="RAJ Middle-Screw").first() is None
        assert ProcessMaster.query.filter_by(processName="RAJ Middle-Front").first() is None


def test_invalid_counts_are_blocked():
    with pytest.raises(ValueError):
        validate_measurement(10, 11, 0)
    with pytest.raises(ValueError):
        validate_measurement(10, 0, 11)


def test_duplicate_process_date_is_blocked(client):
    login(client)
    proc_id = ProcessMaster.query.filter_by(processName="RAJ Middle-Screw").first().id
    payload = {"processId": proc_id, "measurementDate": "2026-07-20", "totalCount": 1, "ngCount": 0, "etcCount": 0, "clusterCount": 1}
    res = client.post("/api/measurements", json=payload)
    assert res.status_code == 409


def test_viewer_cannot_modify(client):
    login(client, "viewer", "viewer1234")
    proc_id = ProcessMaster.query.first().id
    res = client.post("/api/measurements", json={"processId": proc_id, "measurementDate": "2026-07-22", "totalCount": 1, "ngCount": 0, "etcCount": 0, "clusterCount": 1})
    assert res.status_code == 403


def test_filter_query(client):
    login(client)
    res = client.get("/api/measurements?line=RA&start=2026-07-20&end=2026-07-21")
    data = res.get_json()
    assert res.status_code == 200
    assert len(data) >= 2
    assert all(r["line"] == "RA" for r in data)


def test_process_hourly_dummy_matches_daily_totals(client):
    login(client)
    res = client.get("/api/process-hourly?process=RAJ%20Middle-Screw&date=2026-07-20")
    rows = res.get_json()
    assert res.status_code == 200
    assert len(rows) == 24
    assert sum(row["totalCount"] for row in rows) == 1013
    assert sum(row["ngCount"] for row in rows) == 15
    assert sum(row["etcCount"] for row in rows) == 0


def test_process_daily_fills_missing_days_with_dummy_data(client):
    login(client)
    res = client.get("/api/process-daily?process=RAJ%20Middle-Screw&start=2026-07-20&end=2026-07-22")
    rows = res.get_json()
    assert res.status_code == 200
    assert len(rows) == 3
    assert rows[0]["totalCount"] == 1013
    assert rows[0]["isDummy"] is False
    assert rows[2]["totalCount"] > 0
    assert rows[2]["isDummy"] is True


def test_period_comparison(client):
    login(client)
    res = client.get("/api/dashboard?start=2026-07-21&end=2026-07-21")
    data = res.get_json()
    assert data["summary"]["totalCount"] == 5580
    assert "totalCount" in data["comparison"]


def test_dashboard_alerts_for_consecutive_etc_blank_notes(client):
    login(client)
    proc_id = ProcessMaster.query.filter_by(processName="RAJ Middle-Screw").first().id
    user = User.query.filter_by(username="admin").first()
    for day in [date(2026, 8, 1), date(2026, 8, 2), date(2026, 8, 3)]:
        db.session.add(DailyMeasurement(processId=proc_id, measurementDate=day, totalCount=100, ngCount=0, etcCount=1, clusterCount=0, note="", createdBy=user.id, updatedBy=user.id))
    db.session.commit()
    res = client.get("/api/dashboard?start=2026-08-01&end=2026-08-03")
    alerts = res.get_json()["alerts"]
    assert len(alerts) == 1
    assert alerts[0]["processName"] == "RAJ Middle-Screw"
    assert alerts[0]["level"] == "warning"
    assert alerts[0]["blankNoteDates"] == ["2026-08-01", "2026-08-02", "2026-08-03"]


def test_consecutive_etc_alert_checks_latest_n_only(client):
    login(client)
    proc_id = ProcessMaster.query.filter_by(processName="RAJ Middle-Screw").first().id
    user = User.query.filter_by(username="admin").first()
    for day, etc in [(date(2026, 8, 1), 1), (date(2026, 8, 2), 1), (date(2026, 8, 3), 1), (date(2026, 8, 4), 0)]:
        db.session.add(DailyMeasurement(processId=proc_id, measurementDate=day, totalCount=100, ngCount=0, etcCount=etc, clusterCount=0, note="", createdBy=user.id, updatedBy=user.id))
    db.session.commit()
    res = client.get("/api/dashboard?start=2026-08-01&end=2026-08-03")
    alerts = [alert for alert in res.get_json()["alerts"] if alert["alertType"] == "etc_streak"]
    assert alerts == []


def test_dashboard_alerts_for_daily_etc_spike(client):
    login(client)
    setting = AppSetting.query.get("etc_daily_increase_threshold")
    setting.value = "0.5"
    proc_id = ProcessMaster.query.filter_by(processName="RAJ Middle-Screw").first().id
    user = User.query.filter_by(username="admin").first()
    db.session.add(DailyMeasurement(processId=proc_id, measurementDate=date(2026, 8, 4), totalCount=1000, ngCount=0, etcCount=1, clusterCount=0, note="", createdBy=user.id, updatedBy=user.id))
    db.session.add(DailyMeasurement(processId=proc_id, measurementDate=date(2026, 8, 5), totalCount=1000, ngCount=0, etcCount=10, clusterCount=0, note="", createdBy=user.id, updatedBy=user.id))
    db.session.commit()
    res = client.get("/api/dashboard?start=2026-08-04&end=2026-08-05")
    alerts = [alert for alert in res.get_json()["alerts"] if alert["alertType"] == "etc_spike"]
    assert len(alerts) == 1
    assert alerts[0]["level"] == "warning"
    assert alerts[0]["date"] == "2026-08-05"
    assert alerts[0]["increase"] == 0.9


def test_dashboard_etc_spike_compares_latest_two_only(client):
    login(client)
    AppSetting.query.get("etc_daily_increase_threshold").value = "0.5"
    proc_id = ProcessMaster.query.filter_by(processName="RAJ Middle-Screw").first().id
    user = User.query.filter_by(username="admin").first()
    db.session.add(DailyMeasurement(processId=proc_id, measurementDate=date(2026, 8, 6), totalCount=1000, ngCount=0, etcCount=1, clusterCount=0, note="", createdBy=user.id, updatedBy=user.id))
    db.session.add(DailyMeasurement(processId=proc_id, measurementDate=date(2026, 8, 7), totalCount=1000, ngCount=0, etcCount=10, clusterCount=0, note="", createdBy=user.id, updatedBy=user.id))
    db.session.add(DailyMeasurement(processId=proc_id, measurementDate=date(2026, 8, 8), totalCount=1000, ngCount=0, etcCount=10, clusterCount=0, note="", createdBy=user.id, updatedBy=user.id))
    db.session.commit()
    res = client.get("/api/dashboard?start=2026-08-06&end=2026-08-08")
    alerts = [alert for alert in res.get_json()["alerts"] if alert["alertType"] == "etc_spike"]
    assert alerts == []


def test_dashboard_alerts_for_stale_process(client):
    login(client)
    AppSetting.query.get("missing_data_days_threshold").value = "1"
    proc = ProcessMaster(type="FAS4.0", line="RC", processName="Stale Process", status="", isActive=True)
    db.session.add(proc)
    db.session.flush()
    user = User.query.filter_by(username="admin").first()
    old_day = datetime.now().date() - timedelta(days=3)
    db.session.add(DailyMeasurement(processId=proc.id, measurementDate=old_day, totalCount=100, ngCount=0, etcCount=0, clusterCount=0, note="", createdBy=user.id, updatedBy=user.id))
    db.session.commit()
    res = client.get("/api/dashboard?type=Unrelated&line=ZZ&process=Hidden")
    alerts = [alert for alert in res.get_json()["alerts"] if alert["alertType"] == "missing_data"]
    stale_alert = next(alert for alert in alerts if alert["processName"] == "Stale Process")
    assert stale_alert["level"] == "notice"


def test_excel_import_validation(app):
    user = User.query.filter_by(username="admin").first()
    rows = [
        {
            "날짜": "2026-07-22",
            "Line": "RA",
            "Type": "FAS2.0",
            "Process": "RAJ Middle-Screw",
            "총체결": 10,
            "NG": 3,
            "Etc": 1,
            "Cluster": 115,
            "비고": "설비점검",
        },
        {
            "날짜": "bad-date",
            "Line": "RA",
            "Type": "FAS2.0",
            "Process": "RAJ Middle-Screw",
            "총체결": "x",
            "NG": 0,
            "Etc": 0,
            "Cluster": 0,
        },
    ]
    result = import_rows(rows, "overwrite", user)
    assert result["created"] == 1
    assert result["failed"] == 1


def test_bulk_text_input_stores_extra_counts(client):
    login(client)
    proc_id = ProcessMaster.query.filter_by(processName="RAJ Middle-Screw").first().id
    text = """\t2026-07-24\t2026-07-25
총체결\t100\t200
NG\t1\t2
진성\t3\t4
미검\t5\t6
과검\t7\t8
Cluster(Upper)\t9\t10
Cluster(Lower(Near))\t11\t12
Cluster(Lower(Far))\t13\t14
Class\t15\t16
ETC\t17\t18"""
    res = client.post("/api/bulk-text", json={"processId": proc_id, "text": text})
    assert res.status_code == 200
    data = res.get_json()
    assert data["failed"] == 0
    row = DailyMeasurement.query.filter_by(processId=proc_id, measurementDate=date(2026, 7, 24)).first()
    assert row.totalCount == 100
    assert row.etcCount == 17
    assert row.trueDefectCount == 3
    assert row.clusterCount == 33
    assert row.clusterLowerFarCount == 13


def test_bulk_text_accepts_spaced_total_and_single_cluster(client):
    login(client)
    proc_id = ProcessMaster.query.filter_by(processName="RAJ Middle-Screw").first().id
    text = """\t2026-07-26\t2026-07-27
총 체결\t300\t400
NG\t3\t4
Cluster\t31\t41
ETC\t5\t6"""
    res = client.post("/api/bulk-text", json={"processId": proc_id, "text": text})
    assert res.status_code == 200
    assert res.get_json()["failed"] == 0
    row = DailyMeasurement.query.filter_by(processId=proc_id, measurementDate=date(2026, 7, 26)).first()
    assert row.totalCount == 300
    assert row.etcCount == 5
    assert row.clusterCount == 31


def test_bulk_text_preserves_blank_excel_cells(client):
    login(client)
    proc_id = ProcessMaster.query.filter_by(processName="RAJ Middle-Screw").first().id
    text = """\t2026-07-28\t2026-07-29
총체결\t100\t200
NG\t1\t2
ETC\t3\t4
비고\t\t재학습"""
    res = client.post("/api/bulk-text", json={"processId": proc_id, "text": text})
    assert res.status_code == 200
    assert res.get_json()["failed"] == 0
    first = DailyMeasurement.query.filter_by(processId=proc_id, measurementDate=date(2026, 7, 28)).first()
    second = DailyMeasurement.query.filter_by(processId=proc_id, measurementDate=date(2026, 7, 29)).first()
    assert first.note == ""
    assert second.note == "재학습"


def test_process_create_defaults_blank_status_and_delete_without_data(client):
    login(client)
    res = client.post("/api/processes", json={"product": "Widget-A", "type": "FAS3.0", "line": "RB", "processName": "No Data Process"})
    assert res.status_code == 201
    proc_id = res.get_json()["id"]
    proc = ProcessMaster.query.get(proc_id)
    assert proc.product == "Widget-A"
    assert proc.status == ""
    res = client.delete(f"/api/processes/{proc_id}")
    assert res.status_code == 200
    assert res.get_json()["mode"] == "deleted"
    assert ProcessMaster.query.get(proc_id) is None


def test_process_info_fields_are_stored_and_exposed(client):
    login(client)
    payload = {"product": "Widget-A", "type": "FAS3.0", "line": "RB", "processName": "Info Process", "orbitVersion": "2026.08.25", "diceRunner": "2.1.9", "ipAddress": "10.0.0.10", "pcInfo": "QA-PC"}
    assert client.post("/api/processes", json=payload).status_code == 201
    row = next(item for item in client.get("/api/processes").get_json() if item["processName"] == "Info Process")
    assert row["ipAddress"] == "10.0.0.10"
    assert row["pcInfo"] == "QA-PC"


def test_process_delete_with_data_deactivates(client):
    login(client)
    proc = ProcessMaster.query.filter_by(processName="RAJ Middle-Screw").first()
    res = client.delete(f"/api/processes/{proc.id}")
    assert res.status_code == 200
    assert res.get_json()["mode"] == "deactivated"
    assert ProcessMaster.query.get(proc.id).isActive is False


def test_inactive_process_delete_removes_data_and_process(client):
    login(client)
    proc = ProcessMaster.query.filter_by(processName="RAJ Middle-Screw").first()
    proc_id = proc.id
    first = client.delete(f"/api/processes/{proc_id}")
    assert first.get_json()["mode"] == "deactivated"
    second = client.delete(f"/api/processes/{proc_id}")
    assert second.status_code == 200
    assert second.get_json()["mode"] == "deleted"
    assert second.get_json()["deletedMeasurements"] >= 1
    assert DailyMeasurement.query.filter_by(processId=proc_id).count() == 0
    assert ProcessMaster.query.get(proc_id) is None


def test_process_panels_top5_and_equipment(client):
    login(client)
    proc = ProcessMaster(product="AC", type="FAS4.0", line="EF", processName="CBoxDrainPan", status="", isActive=True)
    db.session.add(proc)
    db.session.flush()
    user = User.query.filter_by(username="admin").first()
    day = date(2026, 7, 20)
    db.session.add(DailyMeasurement(
        processId=proc.id, measurementDate=day, totalCount=1000, ngCount=30, etcCount=2, clusterCount=0, note="",
        trueDefectCount=10, missedInspectionCount=8, overInspectionCount=6, clusterUpperCount=4,
        clusterLowerNearCount=3, clusterLowerFarCount=2, classCount=1,
        createdBy=user.id, updatedBy=user.id,
    ))
    db.session.commit()
    data = client.get("/api/process-panels?process=CBoxDrainPan&product=AC&line=EF&start=2026-07-20&end=2026-07-20").get_json()
    assert [item["name"] for item in data["ngTypes"]] == ["NG_설삽", "NG_Screw없음", "NG_헛돎", "분류실패", "NG_체결위치불량"]
    assert data["ngTypes"][0]["rate"] == rate(4, 12)
    assert {item["level"] for item in data["equipment"]} <= {"green", "orange", "red"}
    assert data["equipment"][-1]["name"] == "Agent"
    assert data["equipment"][0]["level"] in {"green", "orange", "red"}


def test_inspection_records_summary_and_filter(client):
    login(client)
    proc = ProcessMaster(product="AC", type="FAS4.0", line="EF", processName="InspectProc", status="", isActive=True)
    db.session.add(proc)
    db.session.flush()
    user = User.query.filter_by(username="admin").first()
    day = date(2026, 7, 20)
    db.session.add(DailyMeasurement(processId=proc.id, measurementDate=day, totalCount=1000, ngCount=20, etcCount=10,
                                    clusterCount=0, note="", createdBy=user.id, updatedBy=user.id))
    db.session.commit()
    base = "/api/inspection-records?process=InspectProc&product=AC&line=EF&start=2026-07-20&end=2026-07-20"
    data = client.get(base).get_json()
    assert data["summary"]["total"] == len(data["records"]) > 0
    assert data["summary"]["NG"] >= 1
    assert sum(data["summary"][name] for name in ["OK", "NG", "미검사", "기타"]) == data["summary"]["total"]
    assert sum(row["totalCount"] for row in data["hourly"]) == data["summary"]["total"]
    only_ng = client.get(base + "&result=NG").get_json()
    assert {row["result"] for row in only_ng["records"]} == {"NG"}
    detail = client.get(f"/api/inspection-records/{data['records'][0]['serial']}").get_json()
    assert 4 <= len(detail["points"]) <= 6
    point = detail["points"][0]
    assert len(point["torque"]) == 120
    assert all(0 <= item[axis] <= 100 for item in detail["points"] for axis in ("x", "y"))
    ng_point = next((item for item in detail["points"] if item["ng"]), None)
    if ng_point:
        assert max(ng_point["torque"]) < detail["targetTorque"]


def test_agent_image_upload_and_fetch(client, monkeypatch, tmp_path):
    monkeypatch.setenv("AGENT_API_KEY", "unit-test-key")
    blob = b"\xff\xd8" + b"\x00" * 1024 + b"\xff\xd9"
    url = "/api/agent/images/TESTSERIAL0001/0"

    assert client.post(url, data=blob, headers={"X-API-Key": "wrong"}).status_code == 401
    assert client.post("/api/agent/images/bad..serial/0", data=blob, headers={"X-API-Key": "unit-test-key"}).status_code == 400
    assert client.post(url, data=b"not-jpeg", headers={"X-API-Key": "unit-test-key"}).status_code == 400

    saved = client.post(url, data=blob, headers={"X-API-Key": "unit-test-key", "X-Width": "612", "X-Height": "512", "X-Scale": "1/4"})
    assert saved.status_code == 200 and saved.get_json()["bytes"] == len(blob)

    row = InspectionImage.query.filter_by(serial="TESTSERIAL0001", frame=0).one()
    assert (row.width, row.height, row.scaleLabel) == (612, 512, "1/4")

    assert client.get("/api/inspection-images/TESTSERIAL0001/0.jpg").status_code in (302, 401)
    login(client)
    fetched = client.get("/api/inspection-images/TESTSERIAL0001/0.jpg")
    assert fetched.status_code == 200 and fetched.data == blob
    assert client.get("/api/inspection-images/TESTSERIAL0001/3.jpg").status_code == 404
    assert client.get("/api/inspection-records/TESTSERIAL0001").get_json()["images"] == {
        "0": "/api/inspection-images/TESTSERIAL0001/0.jpg"
    }


def agent_post(client, path, payload, key="unit-test-key"):
    return client.post(path, json=payload, headers={"X-API-Key": key})


def test_agent_hourly_report_is_stored_once(client, monkeypatch):
    monkeypatch.setenv("AGENT_API_KEY", "unit-test-key")
    payload = {
        "machine_id": "LINE01_FASTEN",
        "machine_ip": "10.233.117.119",
        "period_start": "2026-08-31T10:00:00+09:00",
        "period_end": "2026-08-31T11:00:00+09:00",
        "class_count": {"ok": 980, "ng": 6},
        "cluster": {"cluster_a": 51, "cluster_b": 49},
    }

    assert agent_post(client, "/api/v1/reports/hourly", payload, key="wrong").status_code == 401
    assert agent_post(client, "/api/v1/reports/hourly", {**payload, "machine_id": "nounderscore"}).status_code == 400
    assert agent_post(client, "/api/v1/reports/hourly", {k: v for k, v in payload.items() if k != "period_end"}).status_code == 400

    first = agent_post(client, "/api/v1/reports/hourly", payload).get_json()
    # 등록되지 않은 설비도 데이터는 받아 둔다. 버리면 현장에서 원인을 찾을 수 없다.
    assert first["saved"] is True and first["status"] == "unregistered"

    # 같은 구간을 재시도해도 한 건으로 남아야 한다.
    second = agent_post(client, "/api/v1/reports/hourly", payload).get_json()
    assert second["received_id"] == first["received_id"]
    assert AgentReport.query.filter_by(reportType="hourly").count() == 1

    report = db.session.get(AgentReport, first["received_id"])
    assert json.loads(report.classCountJson) == {"ok": 980, "ng": 6}
    assert db.session.get(Machine, "LINE01_FASTEN").lastSeenAt is not None

    db.session.get(Machine, "LINE01_FASTEN").isRegistered = True
    db.session.commit()
    third = agent_post(client, "/api/v1/reports/hourly", {**payload, "period_end": "2026-08-31T12:00:00+09:00"})
    assert third.get_json()["status"] == "success"


def test_agent_request_poll_and_ack(client, monkeypatch):
    monkeypatch.setenv("AGENT_API_KEY", "unit-test-key")
    from app.agent_api import create_agent_request

    created = create_agent_request("LINE01_FASTEN", "model_history")
    headers = {"X-API-Key": "unit-test-key"}

    assert client.get("/api/v1/agent-requests?machine_id=LINE01_FASTEN").status_code == 401
    pending = client.get("/api/v1/agent-requests?machine_id=LINE01_FASTEN", headers=headers).get_json()
    assert [item["id"] for item in pending] == [created.id]
    assert pending[0]["request_type"] == "model_history"

    # 다른 설비 이름으로는 ack 되지 않는다.
    assert client.post(f"/api/v1/agent-requests/{created.id}/ack", json={"machine_id": "OTHER_PC"}, headers=headers).status_code == 404

    assert client.post(f"/api/v1/agent-requests/{created.id}/ack", json={"machine_id": "LINE01_FASTEN"}, headers=headers).status_code == 200
    assert db.session.get(AgentRequest, created.id).status == "done"
    assert client.get("/api/v1/agent-requests?machine_id=LINE01_FASTEN", headers=headers).get_json() == []
