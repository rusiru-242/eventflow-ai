"""Service-to-service tokens (HS256, short-lived). See docs/adr/0005-ai-service-authentication.md."""

import uuid
from datetime import UTC, datetime, timedelta

import jwt

from app.core.config import Settings

API_ISSUER = "eventflow-api"
AUDIENCE = "eventflow-ai-service"
ISSUER = "eventflow-ai-service"
API_AUDIENCE = "eventflow-api-service"
SUBJECT = "ai-service"
SCOPES = "ai.read_context ai.submit_proposal"

LIFETIME = timedelta(minutes=2)
MAX_ACCEPTED_LIFETIME = timedelta(minutes=5)
LEEWAY = timedelta(seconds=30)


class TokenRejected(Exception):
    """The token is missing, malformed, expired or signed with another key (401)."""


class TokenForbidden(Exception):
    """A valid signature, but not the API's identity (403)."""


def verify_api_token(token: str, settings: Settings) -> None:
    """Accepts only a fresh token the EventFlow API signed for this service."""
    for secret in settings.accepted_secrets():
        try:
            claims = jwt.decode(
                token,
                secret,
                algorithms=["HS256"],
                audience=AUDIENCE,
                issuer=API_ISSUER,
                leeway=LEEWAY,
                options={"require": ["exp", "iat", "sub", "aud", "iss"]},
            )
        except jwt.InvalidSignatureError:
            continue
        except jwt.PyJWTError as error:
            raise TokenRejected from error
        if claims["exp"] - claims["iat"] > MAX_ACCEPTED_LIFETIME.total_seconds():
            raise TokenRejected
        if claims["sub"] != API_ISSUER:
            raise TokenForbidden
        return
    raise TokenRejected


def create_service_token(settings: Settings) -> str:
    """The token this service presents to the API."""
    if settings.service_shared_secret is None:
        raise TokenRejected
    now = datetime.now(UTC)
    claims = {
        "iss": ISSUER,
        "aud": API_AUDIENCE,
        "sub": SUBJECT,
        "scp": SCOPES,
        "iat": now,
        "nbf": now,
        "exp": now + LIFETIME,
        "jti": uuid.uuid4().hex,
    }
    return jwt.encode(claims, settings.service_shared_secret.get_secret_value(), algorithm="HS256")
