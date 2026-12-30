# Spec Delta

## Purpose

Lets a player establish an account session using only an email address and a short-lived one-time code, without passwords or other reusable account secrets.

## ADDED Requirements

### Requirement: Request an email OTP

The system SHALL accept an email address, create a short-lived login challenge, and send an OTP to that address when delivery is available.

#### Scenario: Valid login request
- **WHEN** a player submits a syntactically valid email address
- **THEN** the system SHALL send a short-lived OTP and present a generic pending-verification state

#### Scenario: Unknown or known email
- **WHEN** a player requests login for an address that is unknown or already registered
- **THEN** the system SHALL use equivalent public responses so it does not disclose account existence

#### Scenario: New challenge replaces the previous pending challenge
- **WHEN** a player requests another code for an address with a pending challenge
- **THEN** the system SHALL invalidate the previous challenge before storing the new one

#### Scenario: Email delivery fails
- **WHEN** OTP delivery cannot be completed
- **THEN** the system SHALL keep the public response generic and non-enumerating
- **AND** it SHALL record the delivery failure internally
- **AND** it SHALL not create an authenticated session

### Requirement: Verify an email OTP

The system SHALL accept only an unexpired, unused OTP for the matching normalized email address.

#### Scenario: Successful verification
- **WHEN** the player submits the correct current OTP
- **THEN** the system SHALL mark the challenge used and establish an authenticated account session

#### Scenario: Invalid verification
- **WHEN** the OTP is wrong, expired, already used, or for another email address
- **THEN** the system SHALL reject the challenge and SHALL keep the player unauthenticated

#### Scenario: Repeated failed verification
- **WHEN** repeated verification attempts exceed the configured limit
- **THEN** the system SHALL invalidate or throttle the challenge and SHALL require a new login request

### Requirement: Manage the authenticated session

The system SHALL expose account actions only to an authenticated session and SHALL provide explicit sign-out.

#### Scenario: Protected account action
- **WHEN** an unauthenticated request attempts to access or mutate account-owned data
- **THEN** the system SHALL reject the request without exposing another user's data

#### Scenario: Sign out
- **WHEN** a player signs out
- **THEN** the system SHALL revoke or invalidate the active account session

### Requirement: Protect OTP requests and secrets

The system SHALL not expose reusable passwords or usable OTP secrets to normal application logs or browser storage.

#### Scenario: OTP request is throttled
- **WHEN** OTP requests exceed the configured request limit
- **THEN** the system SHALL return a retry state with the next allowed request time
- **AND** it SHALL not create a challenge or send another code

#### Scenario: OTP challenge is stored
- **WHEN** a challenge is persisted
- **THEN** the system SHALL store a keyed, non-readable verification representation and SHALL apply expiry
