const keyInput = document.querySelector("#api-key");
const connectButton = document.querySelector("#connect");
const refreshButton = document.querySelector("#refresh");
const updated = document.querySelector("#updated");
const eventBody = document.querySelector("#events-body");

connectButton.addEventListener("click", loadDashboard);
refreshButton.addEventListener("click", loadDashboard);
keyInput.addEventListener("keydown", event => { if (event.key === "Enter") loadDashboard(); });

async function loadDashboard() {
  const apiKey = keyInput.value.trim();
  if (!apiKey) {
    updated.textContent = "API Key를 입력하세요";
    keyInput.focus();
    return;
  }

  setLoading(true);
  try {
    const response = await fetch("/api/v1/dashboard/overview?hours=24", { headers: { "X-API-Key": apiKey } });
    if (!response.ok) throw new Error(response.status === 401 ? "API Key가 올바르지 않습니다" : `조회 실패 (${response.status})`);
    render(await response.json());
    refreshButton.disabled = false;
  } catch (error) {
    updated.textContent = error.message;
    eventBody.replaceChildren(emptyRow("데이터를 불러오지 못했습니다."));
  } finally {
    setLoading(false);
  }
}

function render(data) {
  document.querySelector("#hourly-count").textContent = data.totals.hourly_reports;
  document.querySelector("#model-count").textContent = data.totals.model_changes;
  document.querySelector("#snapshot-count").textContent = data.totals.snapshots;
  document.querySelector("#unregistered-count").textContent = data.totals.unregistered_hourly;
  updated.textContent = `갱신 ${new Date(data.generated_at).toLocaleString("ko-KR")}`;
  document.querySelector("#event-count").textContent = `${data.recent_events.length}건`;
  eventBody.replaceChildren(...(data.recent_events.length ? data.recent_events.map(eventRow) : [emptyRow("최근 24시간 수신 데이터가 없습니다.")]));
}

function eventRow(item) {
  const row = document.createElement("tr");
  const registration = document.createElement("span");
  registration.className = item.is_registered ? "badge" : "badge off";
  registration.textContent = item.is_registered ? "등록" : "미등록";
  append(row, new Date(item.received_at).toLocaleString("ko-KR"));
  append(row, item.machine_id);
  append(row, item.report_type);
  const registrationCell = document.createElement("td"); registrationCell.append(registration); row.append(registrationCell);
  append(row, item.model || "-");
  append(row, jsonSummary(item.class_count), "code");
  append(row, jsonSummary(item.cluster), "code");
  return row;
}

function append(row, value, className = "") { const cell = document.createElement("td"); cell.textContent = value; cell.className = className; row.append(cell); }
function emptyRow(message) { const row = document.createElement("tr"); const cell = document.createElement("td"); cell.colSpan = 7; cell.className = "empty"; cell.textContent = message; row.append(cell); return row; }
function jsonSummary(value) { if (!value) return "-"; try { return Object.entries(JSON.parse(value)).map(([key, count]) => `${key}: ${count}`).join(", "); } catch { return "-"; } }
function setLoading(loading) { connectButton.disabled = loading; refreshButton.disabled = loading || !keyInput.value.trim(); updated.textContent = loading ? "조회 중..." : updated.textContent; }
