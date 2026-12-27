# Vocabula build progress 34, 27 December 2026: terms in capitals in Translation check, and 0.1.10 (#147, #149)

## Kickoff prompt for the next session

Read `CLAUDE.md` and note 34.  Everything below is merged and 0.1.10 is released.  Board 11 has #24 and #25 in Todo;
#25 can use the 0.1.10 installer.  #138, #140 and #141 are in Backlog, and #133 is there too, blocked.

## Agreed

- #147: a term in capitals is found only in the same capitals.  The rule is on the issue.
- Right matches lost by it are accepted: "pdf" for "PDF", "rpm" for "RPM", "NOx" for "NOX".
- "PCs", "DVDs" and "NGOs" stay not found for "PC", "DVD" and "NGO" in English: the stemmer leaves them as they are.

## Done

- #147 (PR #148): `TranslationCheck.Contains` compares the capitals too, with a stemmer and without one.
  - `InCapitals` picks the term's words the rule covers: two or more letters, all capitals, or a term that is one capital
    letter.  `Letters` reads them from the text and the term as they are written, not folded.
  - The stems still have to be equal, so the rule only takes matches away.  A place that doesn't fit is passed over.
- Two cases the issue doesn't mention, both in the TDD:
  - "COVID-19" is treated like "PAPER TRAY", so "Covid-19" is still found.
  - "LEDS" in a heading in capitals isn't found for "LED", because only small letters can follow.
- #149 (PR #150): 0.1.10, released with multifariousRelease.  After the release commit the folder was on `main` instead
  of the release branch, cause unknown; `git switch` to the release branch put it right before the merge.

## Checked

- The whole solution on #147's branch: 0 warnings, 0 errors.
- CI's test command there: 748 passed, 0 failed, 37 skipped.  Of the 37, the 23 that need the test data folder pass with
  it.  The other 14 weren't run: 12 full-vocabulary stemmer tests and 2 that only write sample files.
- 42 new test cases in `TranslationCheckTests`; 21 of them failed before the change.
- The help pages exported, and the results table read.
- CI and CodeQL pass on `main` at the release commit, and the tag `v0.1.10` is on it.

## Documents

- TDD 9.21, help `translation-check.md`, changelog under 0.1.10.

## Hand checks still to do

- Translation check with a real translation tool, into English with "IT" as the preferred term: a line with only "it"
  shows "Not used", and a line with "IT" shows "Used".
- From note 33: a marked part over 50 lines (Show all appears and shows the rest); two marked parts in one answer (one
  frame, in order); the Assistant in Arabic or Hebrew with a marked part (the figures read in the right order).
- From note 32: the installer's options page in Arabic and Simplified Chinese; opening, editing and saving `.ttb` and
  `.sdltb` with the new SQLite library; an update from inside vocabula, now to 0.1.10; #25; the Weava checks in note 30.

## Follow-ups

- Not raised: term extraction can mark a candidate as known because of a term in capitals, "aid" for "AIDS".
  `CandidateExtractor.MarkKnown` looks terms up with `SearchIndex.FindSame`, folded and by stem.  Read in the code, not
  tried.
- From note 33: #140 and #141, and the two interface texts from #139 are unreviewed translations, like the others.
- From note 32: #133, and Ready for AI translation could flag a source term that contains another entry's source term
  (not raised).
