"""Pieces shared by the proposal schemas."""

from typing import Literal

MONEY = r"^\d{1,12}(\.\d{1,2})?$"
Severity = Literal["Info", "Warning", "Blocking"]
Category = Literal["Venue", "Equipment", "Catering", "Staffing", "Marketing", "Other"]
