# syntax=docker/dockerfile:1
# Pinned to a patch release and Debian release; bump deliberately.
FROM python:3.12.11-slim-bookworm AS base

ENV PYTHONDONTWRITEBYTECODE=1 \
    PYTHONUNBUFFERED=1 \
    PIP_NO_CACHE_DIR=1 \
    PIP_DISABLE_PIP_VERSION_CHECK=1

WORKDIR /app

# Install dependencies first for better layer caching.
COPY pyproject.toml README.md ./
COPY app ./app
RUN pip install .

# Run as an unprivileged user.
RUN useradd --create-home --uid 10001 appuser
USER appuser

# The platform sets PORT (Render's private services default to 10000); locally it is 8000. Anything but ENVIRONMENT=Development is production:
# the service then refuses to start without BACKEND_BASE_URL and a strong SERVICE_SHARED_SECRET (docs/DEPLOYMENT.md).
ENV PORT=8000
EXPOSE 8000

HEALTHCHECK --interval=30s --timeout=3s --start-period=10s --retries=3 \
  CMD python -c "import os,urllib.request,sys; sys.exit(0 if urllib.request.urlopen('http://127.0.0.1:%s/health/live' % os.environ.get('PORT','8000'), timeout=2).status == 200 else 1)"

# Shell form of exec so $PORT is expanded and uvicorn still receives the stop signal.
CMD ["sh", "-c", "exec uvicorn app.main:app --host 0.0.0.0 --port ${PORT:-8000}"]
