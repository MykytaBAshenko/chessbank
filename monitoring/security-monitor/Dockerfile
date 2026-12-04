FROM aquasec/trivy:0.58.2 AS trivy

FROM python:3.12-slim

RUN apt-get update \
    && apt-get install -y --no-install-recommends ca-certificates curl \
    && rm -rf /var/lib/apt/lists/* \
    && pip install --no-cache-dir bandit

COPY --from=trivy /usr/local/bin/trivy /usr/local/bin/trivy

WORKDIR /app
COPY app.py /app/app.py

RUN useradd -r -u 10001 -m scanner \
    && mkdir -p /home/scanner/.cache/trivy \
    && chown -R scanner:scanner /home/scanner /app

ENV HOME=/home/scanner
ENV TRIVY_CACHE_DIR=/home/scanner/.cache/trivy

EXPOSE 9105

HEALTHCHECK --interval=15s --timeout=5s --start-period=10s --retries=5 \
  CMD curl -fsS http://127.0.0.1:9105/health || exit 1

USER scanner

CMD ["python3", "-u", "/app/app.py"]
