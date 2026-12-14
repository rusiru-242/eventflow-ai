import time
from datetime import UTC, datetime, timedelta

import pytest
from fastapi.testclient import TestClient

from app.core.security import create_service_token
from app.main import create_app
from tests.conftest import SECRET, FakeBackend, api_token, make_settings, run_body


def post(client: TestClient, token: str | None) -> int:
    body = run_body()
    headers = {"Idempotency-Key": body["dispatchId"]}
    if token is not None:
        headers["Authorization"] = f"Bearer {token}"
    return client.post("/v1/runs", json=body, headers=headers).status_code


@pytest.fixture
def client(backend: FakeBackend) -> TestClient:
    import httpx

    return TestClient(create_app(make_settings(), backend_transport=httpx.MockTransport(backend)))


def test_accepts_the_apis_token(client: TestClient) -> None:
    assert post(client, api_token()) == 202


@pytest.mark.parametrize(
    "token",
    [
        None,
        "not-a-token",
        api_token(secret="another-secret-0123456789-0123456789"),  # noqa: S106
        api_token(aud="eventflow-api-service"),
        api_token(iss="someone"),
        api_token(exp=datetime.now(UTC) - timedelta(minutes=5), iat=datetime.now(UTC) - timedelta(minutes=7)),
        api_token(exp=int(time.time()) + 3600),
    ],
    ids=["missing", "garbage", "wrong-key", "wrong-audience", "wrong-issuer", "expired", "long-lived"],
)
def test_rejects_other_tokens_with_401(client: TestClient, token: str | None) -> None:
    assert post(client, token) == 401


def test_rejects_another_identity_with_403(client: TestClient) -> None:
    assert post(client, api_token(sub="someone-else")) == 403


def test_the_services_own_token_cannot_call_it(client: TestClient) -> None:
    assert post(client, create_service_token(make_settings())) == 401


def test_accepts_the_previous_secret_during_rotation(backend: FakeBackend) -> None:
    previous = "previous-secret-0123456789-0123456789"
    client = TestClient(create_app(make_settings(service_shared_secret_previous=previous)))
    assert post(client, api_token(secret=previous)) == 202


def test_without_a_secret_nothing_is_accepted_and_readiness_says_so() -> None:
    client = TestClient(create_app(make_settings(service_shared_secret=None)))

    assert post(client, api_token()) == 401
    assert client.get("/health/live").json() == {"status": "ok"}
    ready = client.get("/health/ready")
    assert ready.status_code == 503
    assert ready.json() == {"status": "unavailable"}
    assert SECRET not in ready.text


def test_health_needs_no_token_and_no_docs_are_served(client: TestClient) -> None:
    assert client.get("/health/live").status_code == 200
    assert client.get("/health/ready").status_code == 200
    assert client.get("/openapi.json").status_code == 404
