# Is a time-zone library worthwhile without changing a business day?

Type: prototype
Status: claimed
Blocked by: None

## Session handoff — owner decision pending

Resume this existing claim rather than picking another unclaimed ticket. The [interactive comparison](../prototypes/calendar-parity.html) has already been presented. No answer or change to metric semantics has been approved.

- The probe ran the real `BusinessCalendar` against a minute-by-minute earliest-valid-instant model for 12 minute-aligned fixtures using system rules and a synthetic zone. **Not an executable NodaTime or bundled TZDB comparison.** Ordinary days, a holiday, half-open and fractional cases, the Windows ID example and eligible 23/25-hour days agreed. Sunday was deliberately eligible for transition examples.
- Havana's repeated midnight yielded 0 versus 0.04 days. In a synthetic ten-minute weekday gap the current 15-minute search missed five minutes. For Apia's skipped date and the preceding day the model lacked a boundary, not a measured zero. Do not infer production impact or baseline parity from these examples.
- Ask the owner whether to retain today's figures while treating any boundary correction as a separate numerical-correctness decision. Cover skipped-date policy, pooled baseline verification, rule-version evidence and Windows checks before closing. Broader temporal modeling and final package selection remain separate.
- The `eng/CalendarProbe/` sources, synthetic results and demo are preserved on `prototype/calendar-parity` at `8b8400c`. The demo is also available on the planning branch.
- After agreement, append `## Answer`, update status, map and `docs/decisions.md` using the next free decision number. Continue one decision per session. The expanded map already incorporates the three original reviews; no session transcript is needed.

## Question

Compare `BusinessCalendar.StartOfDay` and a narrow NodaTime adapter, not a wholesale replacement of time types. The current invalid-midnight search advances by 15 minutes and uses the system offset; [NodaTime AtStartOfDay](https://nodatime.org/3.3.x/api/NodaTime.DateTimeZone.html) selects the earliest valid time and can throw when an entire date is skipped. A change in zone data alone may change historical results.

With synthetic dates and the owner, compare ordinary and holiday boundaries, 23/25-hour days, an ambiguous or absent midnight, a skipped local date, a half-open interval ending at midnight, fractional days and baseline pooling. Distinguish system zone rules from bundled TZDB and preserve accepted Windows/IANA IDs, stored UTC millisecond precision and consistent report dates. Keep the rule that a whole eligible local day counts as one business day.

State whether current behavior, a targeted correction or an adapter is warranted for calendar boundaries. Leave broader adoption to [Would NodaTime improve temporal domain modeling, reproducibility and cross-platform consistency?](36-temporal-domain.md) and final package selection. Document any differing figures separately: do not adopt a numerical change under a hardening spec. Identify evidence needed for versioning if zone rules change and a condition under which to defer the dependency.
