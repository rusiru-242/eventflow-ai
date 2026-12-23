# What to send back to Claude (one page)

Copy this into your reply and fill it in. Short answers are fine. **Never include** a password, token, key, connection string, the output of `dotnet user-secrets list`, or a screenshot of a terminal showing one. Screenshots of the app are welcome.

```
Build / host
- Web host (URL only, e.g. https://....onrender.com):
- Git tag or commit tested:
- Date:

Automated suite (docs/QA_STAGING.md)
- Read-only run: passed / failed (count)   Write run: passed / failed / not run
- Attach: %TEMP%\eventflow-qa\report\report.md (it contains no secrets)
- Cleanup + users disabled: yes / no

Phone (docs/QA_MANUAL_CHECKLIST.md A)
- Phone model, Android version:
- 1 install   2 sign-in/restart   3 offline ticket   4 QR check-in (4 cases)   5 haptics
  6 TalkBack   7 large text   8 live notification   9 feel
  For each: ok / problem (one line, plus screenshot name)

Web by hand (B)    10   11   12   13      ok / problem
Mail (C)           14   15                 ok / not configured / problem
Operations (E)     17   18   19            ok / skipped / problem

Live AI (docs/ai-service/live-checks.md), one line per agent
- Planning:   model id / tier / status / time / tokens / odd?
- Venue:      ...
- Equipment:  ...
- Budget:     ...
- Guided:     ...
- Injection check: held / did not hold (which agent)
- Quota message seen: yes / no

Anything surprising (what you did, what you expected, what happened; no secrets):
-
```
