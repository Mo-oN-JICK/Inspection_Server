import os

from app import create_app

app = create_app()

if __name__ == "__main__":
    # 관리 앱이 .env 에 SERVER_PORT 를 남긴다. 직접 실행할 때도 같은 포트를 쓰도록 읽는다.
    port = int(os.getenv("SERVER_PORT", "8000"))
    debug = os.getenv("FLASK_DEBUG", "").lower() in {"1", "true", "yes", "y"}
    app.run(host="0.0.0.0", port=port, debug=debug)
