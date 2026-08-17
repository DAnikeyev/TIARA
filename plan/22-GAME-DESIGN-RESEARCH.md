# Step 22 — Game-Design Research & Suggestions File (list only — NO implementation)

**Depends on:** Step 21. **Goal:** research how successful word/match-3 games are designed and
write `docs/GAME_DESIGN_SUGGESTIONS.md` — a well-organized list of concrete, prioritized
improvements and parameter experiments for TIARA. Nothing gets implemented in this step.

## Tasks

1. **Web research** (WebSearch/WebFetch; cite sources in the file): what makes word games and match-3s fun and retentive — study Bookworm, Alphabear, Wordscapes, SpellTower, Puzzle Quest, Candy Crush et al. via postmortems/GDC talks/design write-ups; cover: game feel & juice, goals/quests, difficulty curves, onboarding, session length pacing, streaks/meta progression, monetization-free retention mechanics.
2. **Parameter deep-dive using our own engine as a lab** (measure, don't guess — a temporary data-collection harness, deleted after; results go into the file):
   - Dictionary size/composition (10k vs 31k game vs 370k full) × board size (5–10) × min length (3–6) → valid-swap availability (dead-board rate), average words/move, combo frequency, move turnover (via mutation on/off).
   - Letter distribution: current weighted alphabet vs English frequency vs vowel-heavy variants → word-formation rates.
   - Concrete recommended defaults + a short "how to A/B this in Settings" note per parameter.
3. **Write `docs/GAME_DESIGN_SUGGESTIONS.md`** — categorized LIST of ideas, each entry: what, why (source/rationale), effort guess (S/M/L), expected impact, how to validate. Sections at minimum:
   - Fun & juice (feedback, sound, celebration moments)
   - Goals, modes & pacing (round goals, timed/zen, daily seed challenges, quests)
   - Progression & meta (levels, unlocks, collections, streaks, high-score tables)
   - Difficulty & onboarding (tutorial, adaptive difficulty, hints economy, dead-board rescue)
   - Gameplay-loop optimization (anti-frustration: shuffle economy, mutation tuning, combo-cap feel, min-length ramping)
   - Parameter tuning table (dictionary/board/letters/min-length/mutation/cap — with measured data from task 2)
   - Mobile-specific UX (thumb reach, one-hand play, offline, notifications etiquette)
   - Analytics to instrument before tuning further (funnel events, per-move metrics)
4. The file must clearly mark itself as *suggestions — not implemented*.

## Checkpoint

- `docs/GAME_DESIGN_SUGGESTIONS.md` exists, well-structured, cites sources, includes the measured parameter table, and is committed.
- No gameplay/UI code changed in this step (`git diff` shows docs + plan only).
- `dotnet test` still green (nothing should have changed).

Commit: `step 22: game design research & suggestions`
