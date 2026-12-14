"""Route dependencies."""

from typing import Annotated

from fastapi import Depends, HTTPException, Request, status
from fastapi.security import HTTPAuthorizationCredentials, HTTPBearer

from app.core.config import Settings
from app.core.security import TokenForbidden, TokenRejected, verify_api_token
from app.graphs.runner import RunManager

_bearer = HTTPBearer(auto_error=False)


def settings_of(request: Request) -> Settings:
    settings: Settings = request.app.state.settings
    return settings


def require_api(
    credentials: Annotated[HTTPAuthorizationCredentials | None, Depends(_bearer)],
    settings: Annotated[Settings, Depends(settings_of)],
) -> None:
    """Only the EventFlow API, with a fresh service token."""
    unauthorized = HTTPException(
        status.HTTP_401_UNAUTHORIZED, "A valid service token is required.", headers={"WWW-Authenticate": "Bearer"}
    )
    if credentials is None:
        raise unauthorized
    try:
        verify_api_token(credentials.credentials, settings)
    except TokenForbidden as error:
        raise HTTPException(status.HTTP_403_FORBIDDEN, "This identity may not call the service.") from error
    except TokenRejected as error:
        raise unauthorized from error


def run_manager(request: Request) -> RunManager:
    manager: RunManager = request.app.state.runs
    return manager
