# TIARA — Game Design Suggestions

> **Status: suggestions — NOT implemented.** This file is the Step 22 deliverable: a
> prioritized list of ideas for making TIARA more fun, tuned, and retentive, grounded in
> how successful word/match-3 games are designed and in measurements from our own engine.
> Nothing here is built; each item says what, why, cost, impact, and how to validate.
> Sources are linked at the bottom.

## 1. Fun & juice (feedback that makes every input feel alive)

The genre's core lesson — from the classic ["Juice it or Lose It" GDC talk](https://www.youtube.com/watch?v=Fy0aCDmgnxg)
— is that a game feels alive when everything responds: cascades should feel earned and
celebrated, not just observed.

| # | Idea | Why | Effort | Impact | Validate by |
|---|------|-----|--------|--------|-------------|
| 1.1 | **Sound design pass**: soft tile pick, word-clear chord that rises with word length, combo pitch ladder, dull thud on invalid word, fanfare on new best | Audio is half of juice; Bookworm-style games live on the clearing *feel* | M | High | Playtest: 5 users, ask "does clearing a word feel good?" before/after |
| 1.2 | **Word-length celebration tiers**: 5–6 letters = glow, 7–8 = popup + shake, 9+ = full-board shimmer + banner | Longer words are the skill expression; reward them visibly (Wordscapes' bonus-word moments) | S | Med | Session length A/B |
| 1.3 | **Combo meter that fills and decays**: chained words within a move (or across quick moves) fill a bar; a full bar triggers a free shuffle or gold tile | Gives cascades a visible goal beyond score | M | Med | Watch whether players wait/aim for cascades (telemetry: time between moves) |
| 1.4 | **Gold/letter-bonus tiles**: tiles spawned with a rare flag worth ×2/×3 when used in a word (Alphabear's bear-size reward loop) | Random rewards create "just one more" pull | M | High | Words-per-session delta |
| 1.5 | **Screen-shake & particle polish** on 9+ words and ×5+ combos, toggleable | Cheap excitement; keep it optional (accessibility) | S | Med | Playtest |

## 2. Goals, modes & pacing

Match-3 retention is built on short, bounded sessions with clear goals ([match-3 design analysis](https://medium.com/design-bootcamp/design-analysis-of-match-3-games-fb63879ecd8f)).

| # | Idea | Why | Effort | Impact | Validate by |
|---|------|-----|--------|--------|-------------|
| 2.1 | **Round goals**: "score N in M moves" / "find a 7-letter word" / "clear 3 words containing Q" — 3-star grading | Turns a sandbox into a puzzle; stars are the retention currency of the genre | M | High | % players finishing round 1; retry rate |
| 2.2 | **Daily seed challenge**: one seeded board per day, shared leaderboard-ish local best | The [Wordscapes GDC talk](https://www.youtube.com/watch?v=OK54Wl5ozvQ) attributes much of its longevity to daily rituals | S | High | DAU pattern after 2 weeks |
| 2.3 | **Zen mode**: no dead boards, no timer, untimed shuffle — vs **Blitz mode**: 90-second timer, +time per word | Mood segmentation (relax vs adrenaline) widens the audience | M | Med | Mode pick distribution |
| 2.4 | **Journey map**: 20 scripted rounds that gradually introduce parameters (board size, min length, bends, mutation) | Onboarding as content; difficulty curve without settings fiddling | L | High | Funnel: round completion per step |
| 2.5 | **Quest/challenge mix**: every 3rd journey round is a variant (straight-lines-only, no-diagonals, one-bend) | The toggles we already built become content, not just settings | S | Med | Which variants get replayed |

## 3. Progression & meta

| # | Idea | Why | Effort | Impact | Validate by |
|---|------|-----|--------|--------|-------------|
| 3.1 | **Word collection book**: every found word gets a card (first-found date, count); sets give cosmetic rewards | Collection completionism (Alphabear's bears, Wordscapes' scenery) | M | High | Book open rate; long-term retention |
| 3.2 | **Streak system**: daily play streak with escalating small bonuses (seeded hint charges) | Habit loop; classic retention tool | S | Med | D1/D7 retention |
| 3.3 | **Best-score tables per configuration** (not one global): 8×8/min5 vs 6×6/min4 ranked separately | Fair comparisons make records meaningful | S | Low | — |
| 3.4 | **Shuffle economy**: shuffles cost coins earned by words; hint costs more | Scarcity turns our free buttons into decisions (risk vs relief) | M | Med | Shuffle/hint usage curves |

## 4. Difficulty & onboarding

Our engine data (Step 21 scenarios) shows the levers are extremely sensitive: min-word
length alone swings boards from 355k words per 25 moves (20×20/min3) to zero findable
words at min≥6 on tiny boards.

| # | Idea | Why | Effort | Impact | Validate by |
|---|------|-----|--------|--------|-------------|
| 4.1 | **Interactive tutorial**: 3 scripted boards teaching swap → word → combo → hint (the current How-to-Play is text-only) | First-session clarity; the genre's audience skews casual | M | High | % players reaching 10 moves |
| 4.2 | **Adaptive assist**: after 3 failed swaps, softly pulse a hint-able pair unprompted | Frustration is the #1 casual churn driver ([why match-3 is addictive](https://www.linkedin.com/pulse/why-match-3-games-so-addictive-mindstudiosgames-21spf) — keep the "flow" channel wide) | S | High | Churn at move 3–10 |
| 4.3 | **Dead-board rescue**: auto-offer a free shuffle with a "board evolved" message instead of a passive hint | Dead boards currently end runs; rescue keeps sessions alive | S | Med | Dead-board → continued-session rate |
| 4.4 | **Difficulty label on settings presets** ("Relaxed / Classic / Expert") instead of raw parameters | Parameters intimidate; presets invite | S | Med | Settings open→apply rate |

## 5. Gameplay-loop optimization

| # | Idea | Why | Effort | Impact | Validate by |
|---|------|-----|--------|--------|-------------|
| 5.1 | **Re-tune the aging mutation**: currently every wave mutates one letter with >2 copies; measure whether it *helps* (board freshness) or *hurts* (destroys player-set-up words). Consider mutating only letters NOT part of any dormant word, or a slower cadence (every 2nd wave) | The mechanic is our differentiator but was never playtested against alternatives | S | High | A/B words-per-move and perceived fairness |
| 5.2 | **Cap feel**: at ×11 cap the cascade just stops; consider letting the cap trigger a celebration + bonus score instead of a silent stop | Ending on a high note turns a technical guard into a moment | S | Med | — |
| 5.3 | **Dormant words as feature**: show a subtle "2 words sleeping on the board" counter (detectable via the solver) | Teaches players to see the board; makes the no-combo mode strategic | M | Med | Words-per-move in no-combo mode |
| 5.4 | **Endless vs round loop**: today the game never ends (until dead). Add round arcs with escalating min-length (5→6→7 every N words) | Rising tension inside a session | S | High | Session length distribution |

## 6. Parameter tuning (measured, not guessed)

Benchmarks from Step 21 (all medians, optimized build): dictionary build 31k ≈ 39 ms,
370k ≈ 530 ms; one 8×8 112-swap hint sweep ≈ 30 ms; a full move ≈ 0.7 ms — so any
parameter combination is computationally free; tuning is purely a *design* question.

Baseline recommendations from the scenario data (Step 21) and the letter-frequency
literature ([Scrabble's 42:56 vowel:consonant ratio](https://en.wikipedia.org/wiki/Scrabble_letter_distributions),
[a data-driven method](https://george.mand.is/2018/12/better-letter-distributions-for-word-games/)):

- **Dictionary**: 31k game list is the right default — the 9.3k list starves boards
  (rare/dead boards at min 5), the 370k list floods them (60k+ words per 8 moves at
  min 3 makes choices meaningless). Keep 10k/full as difficulty modifiers, not defaults.
- **Board size**: 8 is the sweet spot for mouse; 6–7 likely better for touch (thumb reach).
- **Min word length**: 5 default is right for the 31k list; 4 works from 6×6 up; 3 only
  on 10×10+ or as a "warm-up" preset.
- **Letters**: our flat-vowel default (~36% vowels) sits between English text frequency
  and Scrabble's 42%; a Scrabble-weighted set should be A/B-tested against it — the
  Scrabble set was [tuned by playtesting, not raw frequency](https://boardgames.stackexchange.com/questions/23852/origin-of-scores-for-letters-in-scrabble-in-relation-to-their-frequency-in-a-la).
- **Mutation/cap**: cap 10 is invisible in normal play (measured max natural depth ~9);
  keep. Mutation cadence: see 5.1.

**Measured matrix** (Step 22 harness, deleted after the run; 20 seeded boards per cell,
10 random valid moves each; deadRate = boards born with zero valid swaps; swaps = mean
valid swaps at birth; w/mv = mean words formed per successful move; combo = mean combo
depth; the ×10-cap-bound cells show 10.00):

| dict | letters | board | min | deadRate | swaps | w/mv | combo |
|------|---------|-------|-----|----------|-------|------|-------|
| 10k | flat-default | 5 | 5 | **0.20** | 4.1 | 1.3 | 0.17 |
| 10k | vowel-heavy | 5 | 5 | **0.20** | 2.9 | 1.3 | 0.12 |
| 10k | scrabble-freq | 5 | 5 | 0.05 | 5.7 | 1.4 | 0.22 |
| 10k | flat-default | 8 | 5 | 0.00 | 21.9 | 2.1 | 0.59 |
| game31k | flat-default | 5 | 5 | 0.05 | 10.1 | 1.6 | 0.32 |
| game31k | vowel-heavy | 5 | 5 | **0.10** | 6.2 | 1.3 | 0.17 |
| game31k | scrabble-freq | 5 | 5 | 0.00 | 12.1 | 1.9 | 0.39 |
| game31k | flat-default | 8 | 4 | 0.00 | 101.8 | 332.0 | 9.98 |
| game31k | scrabble-freq | 8 | 4 | 0.00 | 105.5 | 280.5 | 9.66 |
| **game31k** | **flat-default** | **8** | **5** | **0.00** | **46.5** | **5.7** | **1.88** |
| game31k | scrabble-freq | 8 | 5 | 0.00 | 56.3 | 5.8 | 1.75 |
| game31k | vowel-heavy | 8 | 5 | 0.00 | 32.5 | 2.1 | 0.52 |
| full370k | flat-default | 8 | 5 | 0.00 | 93.8 | 116.7 | 8.96 |
| full370k | *any* | 8 | 3 | 0.00 | ~112 | 5,900–8,500 | 10.00 (cap) |
| game31k | *any* | 8 | 3 | 0.00 | ~111 | 1,400–2,500 | 10.00 (cap) |

Takeaways the numbers force:

1. **The shipped default (31k, 8×8, min 5, flat-vowel) is well-chosen**: zero dead
   boards, ~47 options per position, ~5.7 words per move with combos ~×2.9 — busy but
   not chaotic.
2. **Scrabble-frequency letters beat both alternatives at min 5** (56 vs 46 valid swaps
   at birth, same words/move) — the strongest data-backed tuning candidate; vowel-heavy
   is consistently the worst (dead boards, starved choice) and should be dropped as a
   recommendation anywhere.
3. **The 10k dictionary is borderline at min 5** (5–20% dead boards on 5×5): keep it
   only as an "expert scarcity" preset, never the default.
4. **min-word 3 is fireworks mode** (every move cascade-caps) — fine as a chaos preset,
   wrong for the main game.
5. **full370k + min ≤ 4 is meaningless choice** (every adjacent pair forms words;
   words/move in the hundreds+): modifier only.

## 7. Mobile-specific UX (for the Android frontend)

| # | Idea | Why | Effort |
|---|------|-----|--------|
| 7.1 | Portrait-first layout, bottom-half board, thumb-reachable actions | [Match-3 UX analyses](https://medium.com/design-bootcamp/design-analysis-of-match-3-games-fb63879ecd8f) hammer one-handed portrait play | M |
| 7.2 | Swipe-select input (the drag-trail interaction) on touch | Tap-tap-swap is clumsy on glass; Bookworm-style drag is native to touch | M |
| 7.3 | Offline-first + cloud-save of highscore/config via OS backup | Word games are played in dead zones (commutes) | S |
| 7.4 | Respect OS theme/font scaling; large hit targets (≥48dp) | Accessibility for the casual audience | S |

## 8. Analytics to instrument before tuning further

Cheap event log (local, privacy-friendly; ship in the NLog debug stream):

- per move: success/fail, word lengths, combo depth, time-since-last-move
- per board: valid-swap count at birth (we can compute), moves until dead
- per session: rounds played, shuffle/hint usage, quit point (move index)
- funnel: first-open → 1st word → 10th move → next-day return

These four numbers answer almost every tuning question above without guesswork.

## Sources

- [Juice it or Lose It — GDC talk, Jonasson & Purho](https://www.youtube.com/watch?v=Fy0aCDmgnxg)
- [Design Analysis of Match-3 Games — Medium/Design Bootcamp](https://medium.com/design-bootcamp/design-analysis-of-match-3-games-fb63879ecd8f)
- [Why Match-3 Games Are So Addictive — Mind Studios](https://www.linkedin.com/pulse/why-match-3-games-so-addictive-mindstudiosgames-21spf)
- [Wordscapes: How the World's Most Successful Word Game — GDC Superstar Session](https://www.youtube.com/watch?v=OK54Wl5ozvQ)
- [Thoughts on Designing Word-Building Games — Robin David](https://medium.com/@robin.david/thoughts-on-word-building-games-f530792a46e1)
- [The Fun of Language Development with Bookworm Adventures — Game Developer](https://www.gamedeveloper.com/game-platforms/analysis-the-fun-of-language-development-with-i-bookworm-adventures-i-)
- [Alphabear — Spry Fox design notes](https://www.spryfox.com/our-games/alphabear/)
- [Scrabble letter distributions — Wikipedia](https://en.wikipedia.org/wiki/Scrabble_letter_distributions)
- [Better Letter Distributions for Word Games — George Mandis](https://george.mand.is/2018/12/better-letter-distributions-for-word-games/)
- [Origin of Scrabble letter scores — Board & Card Games StackExchange](https://boardgames.stackexchange.com/questions/23852/origin-of-scores-for-letters-in-scrabble-in-relation-to-their-frequency-in-a-la)
- [A Frequency Analysis on Wordle — Towards Data Science](https://towardsdatascience.com/a-frequency-analysis-on-wordle-9c5778283363)
