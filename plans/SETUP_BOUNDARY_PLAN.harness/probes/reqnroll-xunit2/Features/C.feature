Feature: Boundary C

Background:
  Given a muffin is seeded in the database

Scenario: S15 the Background seeds and the scenario starts with a When
  When the muffins are fetched
  Then the answer is good

Scenario: S16 the same again
  When the muffins are fetched
  Then the answer is good
