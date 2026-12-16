"""Free text on its way to the model (``scrub_input``) and on its way into a proposal (``clean_output``).

Input: e-mail addresses, phone numbers, long digit strings and links are replaced, and angle brackets are removed so
the text cannot imitate the delimiters of the prompt. Output: links, HTML and markdown links are stripped.
"""

import re

_EMAIL = re.compile(r"[^\s@<>()\[\]\"',;:]+@[^\s@<>()\[\]\"',;]+\.[A-Za-z]{2,}")
_URL = re.compile(
    r"(?i)\b(?:https?://|ftp://|www\.)\S+|\b[a-z0-9-]+(?:\.[a-z0-9-]+)*\.(?:com|net|org|io|lk|co|info|biz|xyz|ru|cn)\b/?\S*"
)
# A run of digits that may be separated by spaces, dots, dashes or brackets, with at least 7 digits in it (phone
# numbers, card and account numbers, national ids).
_NUMBER = re.compile(r"(?<![\w.])\+?\(?\d(?:[\s().-]?\d){6,}")
_MD_LINK = re.compile(r"!?\[([^\]]*)\]\([^)]*\)")
_TAG = re.compile(r"</?[A-Za-z!][^>]*>")
_CONTROL = re.compile(r"[\x00-\x08\x0b\x0c\x0e-\x1f\x7f]")
_SPACES = re.compile(r"[ \t]+")


def scrub_input(text: str | None) -> str | None:
    if text is None:
        return None
    text = _CONTROL.sub("", text)
    text = _EMAIL.sub("[email]", text)
    text = _URL.sub("[link]", text)
    text = _NUMBER.sub("[number]", text)
    text = text.replace("<", " ").replace(">", " ")
    return _SPACES.sub(" ", text).strip()


def clean_output(text: str) -> str:
    """Plain text only: no links, HTML or markdown links, no control characters."""
    text = _CONTROL.sub("", text)
    text = _MD_LINK.sub(r"\1", text)
    text = _TAG.sub("", text)
    text = _EMAIL.sub("", text)
    text = _URL.sub("", text)
    text = text.replace("<", "").replace(">", "")
    return _SPACES.sub(" ", text).strip()
