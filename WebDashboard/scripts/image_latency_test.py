"""체결 최종 이미지 축소 전송 지연 테스트.

원본 대비 1/2, 1/4 해상도로 줄인 JPEG을 대시보드 서버에 올리고 다시 내려받아
구간별 소요 시간을 잰다. 무선 AP 환경을 재현하려고 업/다운링크 속도와 RTT를
클라이언트에서 인위로 제한할 수 있다.

사용 예:
  python scripts/image_latency_test.py --source C:/samples/set.jpg \
      --url http://127.0.0.1:8000 --api-key change-me-agent-key \
      --uplink-mbps 8 --downlink-mbps 20 --rtt-ms 25 --sets 5
"""

from __future__ import annotations

import argparse
import http.client
import io
import json
import time
import sys
import urllib.parse
import urllib.request
from datetime import datetime, timezone
from http.cookiejar import CookieJar

try:
    from PIL import Image
except ImportError:  # pragma: no cover - 실행 환경 안내용
    raise SystemExit("Pillow가 필요합니다: pip install Pillow")

FRAMES = 4
CHUNK = 16 * 1024


class Link:
    """대역폭과 RTT를 흉내내는 페이서. mbps가 0이면 제한 없음."""

    def __init__(self, mbps: float, rtt_ms: float) -> None:
        self.bps = mbps * 1_000_000 / 8 if mbps else 0.0
        self.rtt = rtt_ms / 1000

    def handshake(self) -> None:
        if self.rtt:
            time.sleep(self.rtt)

    def pace(self, sent: int, started: float) -> None:
        if not self.bps:
            return
        due = sent / self.bps - (time.perf_counter() - started)
        if due > 0:
            time.sleep(due)

    def chunks(self, data: bytes):
        started = time.perf_counter()
        sent = 0
        for index in range(0, len(data), CHUNK):
            piece = data[index:index + CHUNK]
            sent += len(piece)
            yield piece
            self.pace(sent, started)


def load_source(path: str | None, synth: str) -> Image.Image:
    if path:
        return Image.open(path).convert("RGB")
    width, height = (int(part) for part in synth.lower().split("x"))
    # 합성 원본: 평탄한 색이면 JPEG이 비현실적으로 작아지므로 잡다한 패턴을 넣는다.
    image = Image.new("RGB", (width, height))
    pixels = image.load()
    for y in range(height):
        for x in range(width):
            value = (x * 7 + y * 13) % 256
            pixels[x, y] = (value, (value * 3) % 256, (x ^ y) % 256)
    return image


def encode(image: Image.Image, scale: float, quality: int) -> tuple[bytes, int, int, float]:
    started = time.perf_counter()
    size = (max(1, round(image.width * scale)), max(1, round(image.height * scale)))
    resized = image if scale == 1 else image.resize(size, Image.LANCZOS)
    buffer = io.BytesIO()
    resized.save(buffer, format="JPEG", quality=quality, optimize=False)
    return buffer.getvalue(), size[0], size[1], (time.perf_counter() - started) * 1000


def upload(base: str, api_key: str, serial: str, frame: int, blob: bytes,
           width: int, height: int, label: str, link: Link) -> tuple[float, float]:
    parts = urllib.parse.urlsplit(base)
    conn = http.client.HTTPSConnection(parts.netloc) if parts.scheme == "https" else http.client.HTTPConnection(parts.netloc)
    headers = {
        "Content-Type": "image/jpeg",
        "Content-Length": str(len(blob)),
        "X-Api-Key": api_key,
        "X-Machine-Id": "TEST_AGENT",
        "X-Width": str(width),
        "X-Height": str(height),
        "X-Scale": label,
        "X-Captured-At": datetime.now(timezone.utc).isoformat(),
    }
    link.handshake()
    started = time.perf_counter()
    conn.request("POST", f"{parts.path}/api/agent/images/{serial}/{frame}", body=link.chunks(blob), headers=headers)
    response = conn.getresponse()
    payload = response.read()
    elapsed = (time.perf_counter() - started) * 1000
    conn.close()
    if response.status != 200:
        raise SystemExit(f"업로드 실패 {response.status}: {payload[:200]!r}")
    return elapsed, json.loads(payload)["serverMs"]


def login(base: str, username: str, password: str) -> urllib.request.OpenerDirector:
    opener = urllib.request.build_opener(urllib.request.HTTPCookieProcessor(CookieJar()))
    body = urllib.parse.urlencode({"username": username, "password": password}).encode()
    with opener.open(f"{base}/login", data=body) as response:
        response.read()
    return opener


def download(opener: urllib.request.OpenerDirector, base: str, serial: str, frame: int, link: Link) -> tuple[float, float, int]:
    link.handshake()
    started = time.perf_counter()
    with opener.open(f"{base}/api/inspection-images/{serial}/{frame}.jpg") as response:
        ttfb = (time.perf_counter() - started) * 1000
        read_started = time.perf_counter()
        total = 0
        while True:
            piece = response.read(CHUNK)
            if not piece:
                break
            total += len(piece)
            link.pace(total, read_started)
    return ttfb, (time.perf_counter() - started) * 1000, total


def run(args: argparse.Namespace) -> None:
    source = load_source(args.source, args.synth)
    uplink = Link(args.uplink_mbps, args.rtt_ms)
    downlink = Link(args.downlink_mbps, args.rtt_ms)
    opener = login(args.url, args.username, args.password)
    print(f"원본 {source.width}x{source.height} · 세트 {args.sets}건 × {FRAMES}장 · "
          f"업 {args.uplink_mbps or '무제한'}Mbps / 다운 {args.downlink_mbps or '무제한'}Mbps / RTT {args.rtt_ms}ms\n")

    rows = []
    for scale in args.scales:
        label = f"1/{round(1 / scale)}" if scale != 1 else "1/1"  # HTTP 헤더는 latin-1만 실린다
        blob, width, height, encode_ms = encode(source, scale, args.quality)
        upload_ms = server_ms = download_ms = ttfb_ms = 0.0
        for index in range(args.sets):
            # --serials를 주면 대시보드 검사이력에 실제로 뜨는 serial에 덮어써서 화면으로 확인할 수 있다.
            serial = args.serials[index % len(args.serials)] if args.serials else f"TEST{int(scale * 1000):04d}{index:04d}"
            for frame in range(FRAMES):
                sent, srv = upload(args.url, args.api_key, serial, frame, blob, width, height, label, uplink)
                upload_ms += sent
                server_ms += srv
            for frame in range(FRAMES):
                first, whole, _ = download(opener, args.url, serial, frame, downlink)
                ttfb_ms += first
                download_ms += whole
        sets = args.sets
        rows.append({
            "해상도": f"{label} {width}x{height}",
            "장당KB": len(blob) / 1024,
            "세트KB": len(blob) * FRAMES / 1024,
            "인코딩ms": encode_ms * FRAMES,
            "업로드ms": upload_ms / sets,
            "서버ms": server_ms / sets,
            "TTFBms": ttfb_ms / sets,
            "조회ms": download_ms / sets,
        })

    header = ["해상도", "장당KB", "세트KB", "인코딩ms", "업로드ms", "서버ms", "TTFBms", "조회ms", "합계ms", "시간당세트"]
    print(" | ".join(f"{name:>13}" for name in header))
    print("-" * (16 * len(header)))
    for row in rows:
        total = row["인코딩ms"] + row["업로드ms"] + row["조회ms"]
        agent_ms = row["인코딩ms"] + row["업로드ms"]
        values = [row["해상도"], f"{row['장당KB']:.0f}", f"{row['세트KB']:.0f}", f"{row['인코딩ms']:.0f}",
                  f"{row['업로드ms']:.0f}", f"{row['서버ms']:.1f}", f"{row['TTFBms']:.0f}", f"{row['조회ms']:.0f}",
                  f"{total:.0f}", f"{3_600_000 / agent_ms:.0f}" if agent_ms else "-"]
        print(" | ".join(f"{value:>13}" for value in values))
    print("\n업로드/조회는 세트(4장) 기준 평균. 시간당세트 = 인코딩+업로드만으로 1시간에 처리 가능한 세트 수.")
    print("브라우저 렌더 구간은 대시보드 '세트 검사 이미지' 패널 옆 표시(예: 이미지 4장 320ms)로 확인한다.")


def main() -> None:
    sys.stdout.reconfigure(encoding="utf-8", errors="replace")
    parser = argparse.ArgumentParser(description=__doc__, formatter_class=argparse.RawDescriptionHelpFormatter)
    parser.add_argument("--url", default="http://127.0.0.1:8000", help="대시보드 서버 주소")
    parser.add_argument("--api-key", default="change-me-agent-key", help="AGENT_API_KEY 값")
    parser.add_argument("--source", help="원본 체결 이미지 경로. 없으면 --synth 크기로 합성")
    parser.add_argument("--synth", default="2448x2048", help="원본이 없을 때 합성할 해상도")
    parser.add_argument("--scales", default="1,0.5,0.25", help="시험할 배율 목록")
    parser.add_argument("--quality", type=int, default=80, help="JPEG 품질")
    parser.add_argument("--sets", type=int, default=3, help="배율당 반복할 세트 수")
    parser.add_argument("--serials", default="", help="대시보드 검사이력의 실제 serial 목록(쉼표). 주면 그 serial에 덮어쓴다")
    parser.add_argument("--uplink-mbps", type=float, default=0, help="업링크 제한. 0이면 무제한")
    parser.add_argument("--downlink-mbps", type=float, default=0, help="다운링크 제한. 0이면 무제한")
    parser.add_argument("--rtt-ms", type=float, default=0, help="요청당 왕복 지연")
    parser.add_argument("--username", default="admin")
    parser.add_argument("--password", default="admin1234")
    args = parser.parse_args()
    args.scales = [float(value) for value in args.scales.split(",")]
    args.serials = [value.strip() for value in args.serials.split(",") if value.strip()]
    args.url = args.url.rstrip("/")
    run(args)


if __name__ == "__main__":
    main()
