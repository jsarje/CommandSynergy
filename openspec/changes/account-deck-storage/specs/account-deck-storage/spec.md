# Spec Delta

## Purpose

Lets an authenticated player persist and retrieve the complete deck library from an account, with browser-local state retained for migration and recovery.

## ADDED Requirements

### Requirement: Store account-owned decks

The system SHALL persist each authenticated player's imported decks and active-deck selection independently from every other account.

#### Scenario: Load account library
- **WHEN** an authenticated player opens the workspace
- **THEN** the system SHALL load the player's account library and restore its active deck

#### Scenario: Save a deck mutation
- **WHEN** an authenticated player adds, edits, removes, imports, or replaces a deck
- **THEN** the system SHALL persist the mutation to that player's account library

#### Scenario: Access another account
- **WHEN** an authenticated or unauthenticated request targets account deck data owned by another account
- **THEN** the system SHALL deny access and SHALL not disclose the targeted data

### Requirement: Migrate browser decks automatically

The system SHALL migrate the browser-local deck library as the initial account library immediately after a player's first successful login.

#### Scenario: First login has local decks
- **WHEN** an account has no prior server library and the browser contains one or more local decks
- **THEN** the system SHALL upload the local records and active selection as the initial account library

#### Scenario: Migration succeeds
- **WHEN** all local records are accepted
- **THEN** the system SHALL mark the migration complete and SHALL keep the browser library synchronized

#### Scenario: Migration partially fails
- **WHEN** one or more local records cannot be stored
- **THEN** the system SHALL retain the unsynchronized browser data and SHALL report which records need retry

### Requirement: Synchronize across devices

The system SHALL make account deck mutations available to signed-in devices while preserving a conflict-safe local experience.

#### Scenario: Mutation on another device
- **WHEN** a player's account library changes on another signed-in device
- **THEN** the next workspace load SHALL reflect the account's latest library

#### Scenario: Offline deck editing
- **WHEN** a signed-in player edits a deck while offline
- **THEN** the workspace SHALL preserve the edit locally and SHALL report that account synchronization is pending

#### Scenario: Repeated synchronization succeeds
- **WHEN** the player reconnects
- **THEN** the system SHALL apply pending mutations or present a deterministic conflict choice

### Requirement: Resolve divergent libraries

The system SHALL not silently overwrite divergent account or browser deck records.

#### Scenario: Local and account deck names conflict
- **WHEN** the same deck name exists in both libraries with different contents
- **THEN** the system SHALL offer update-existing, keep-separate-copy, or retry choices

#### Scenario: Identical divergent records
- **WHEN** local and account records represent the same deck with identical normalized content
- **THEN** the system SHALL treat them as one deck and SHALL preserve the active-deck selection deterministically

### Requirement: Preserve privacy and recovery

The system SHALL protect account deck content and SHALL keep a recoverable browser copy of the latest successfully synchronized library.

#### Scenario: Sign out
- **WHEN** a player signs out
- **THEN** the account library SHALL remain stored without unauthorized access
- **AND** the browser SHALL remove account identity and account-only synchronized records from the account cache
- **AND** it SHALL retain an explicitly unauthenticated browser-local recovery copy and unsent mutations
- **AND** account data SHALL require a successful re-authentication before it is available again

#### Scenario: Account sync is unavailable
- **WHEN** the server cannot load or save account data
- **THEN** the system SHALL show a recoverable error and SHALL not claim that unsaved work is synchronized
