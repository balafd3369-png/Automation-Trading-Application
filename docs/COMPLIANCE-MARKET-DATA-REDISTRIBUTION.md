# Market data redistribution — compliance checklist (P0)

**Status:** **Incomplete until signed** — required before **paid subscribers** onboard.

## Question

Does m.Stock’s terms of service allow this flow?

```
m.Stock market data → Trade with Beast platform → paying subscribers (desktop)
```

## Record

| Field | Value |
|-------|--------|
| Reviewer / owner | |
| Date | |
| m.Stock document version / URL | |
| Decision | ☐ Allowed ☐ Conditional ☐ Not allowed ☐ Legal counsel pending |
| Conditions / limits | (e.g. display-only, no redistribution of raw feed, attribution) |
| Next review date | |

## Actions if conditional or not allowed

- [ ] Adjust product (e.g. user brings own m.Stock session — **conflicts with locked worker model**; escalate to product/legal)
- [ ] Alternative licensed feed (`IMarketDataFeed` — e.g. Fyers) per `PHASE0-LOCKED-ARCHITECTURE-AND-IMPLEMENTATION.md`
- [ ] Pause commercial launch until resolved

## Related

- `docs/PHASE0-LOCKED-ARCHITECTURE-AND-IMPLEMENTATION.md` §5.5 P0-6
- Architecture does not replace legal review.