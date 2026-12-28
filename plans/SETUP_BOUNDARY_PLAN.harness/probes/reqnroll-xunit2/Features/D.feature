Feature: Boundary D

Background:
  Given a muffin is seeded in the database
  When the muffins are renamed in the database

Scenario: S22 the Background holds a Given and a When
  When the muffins are fetched
  Then the answer is good
