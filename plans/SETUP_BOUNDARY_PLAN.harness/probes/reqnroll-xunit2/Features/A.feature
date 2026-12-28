Feature: Boundary A

Scenario: S01 Given posts, When fetches
  Given a muffin is posted to the api
  When the muffins are fetched
  Then the answer is good

Scenario: S02 the same again on the same client
  Given a muffin is posted to the api
  When the muffins are fetched
  Then the answer is good

Scenario: S03 Given seeds the database, When fetches
  Given a muffin is seeded in the database
  When the muffins are fetched
  Then the answer is good

Scenario: S04 Given sets up a mock and seeds, When fetches
  Given the supplier mock is set up
  And a muffin is seeded in the database
  When the muffins are fetched
  Then the answer is good

Scenario: S05 Given only sets up a mock, When fetches
  Given the supplier mock is set up
  When the muffins are fetched
  Then the answer is good

@hookseed
Scenario: S06 a hook seeds and there is no Given
  When the muffins are fetched
  Then the answer is good

@hookseed
Scenario: S07 a hook seeds and the Given only sets up a mock
  Given the supplier mock is set up
  When the muffins are fetched
  Then the answer is good

@hookseed
Scenario: S08 a hook seeds and the Given posts
  Given a muffin is posted to the api
  When the muffins are fetched
  Then the answer is good

Scenario: S09 Given seeds, When makes no HTTP call, Then fetches
  Given a muffin is seeded in the database
  When the muffins are renamed in the database
  Then the api still answers

Scenario: S10 Given then Then
  Given a muffin is seeded in the database
  Then the api still answers

Scenario: S11 When Then Given When Then
  When the muffins are fetched
  Then the answer is good
  Given a muffin is seeded in the database
  When the muffins are fetched
  Then the answer is good

@hookseed @startsetup
Scenario: S12 a hook seeds and says StartSetup, and there is no Given
  When the muffins are fetched
  Then the answer is good

@hookseed
Scenario: S13 a hook seeds and a Then is the first step
  Then the api still answers

Scenario Outline: S14 rows <row>
  Given a muffin is seeded in the database
  When the muffins are fetched
  Then the answer is good
  Examples:
    | row |
    | 1   |
    | 2   |

@hookpost
Scenario: S17 a hook posts over the client and there is no Given
  When the muffins are fetched
  Then the answer is good

@hookpost
Scenario: S18 a hook posts over the client and the Given only sets up a mock
  Given the supplier mock is set up
  When the muffins are fetched
  Then the answer is good

Scenario: S19 no Given, and a later When calls StartAction first
  When the muffins are fetched
  And the muffins are fetched after an explicit StartAction
  Then the answer is good

Scenario: S20 a Given, and a later When calls StartAction first
  Given a muffin is seeded in the database
  When the muffins are fetched
  And the muffins are fetched after an explicit StartAction
  Then the answer is good

@hookseed
Scenario: S21 a hook seeds and there is a Given only after the first act
  When the muffins are fetched
  Then the answer is good
  Given a muffin is seeded in the database
  When the muffins are fetched
  Then the answer is good
