# Spec Delta

## Purpose

Keeps the public home page pointing at the current CGS demo video from a single setting, so a newly generated demo can be published without editing page markup.

## ADDED Requirements

### Requirement: Demo video is configured in one place
The website SHALL read the demo video's YouTube ID from one site setting. The home page's player link and its "Watch on YouTube" fallback link MUST both use that setting.

#### Scenario: Publishing a new demo
- **WHEN** a maintainer changes the configured video ID and the site is published
- **THEN** the home page player and fallback link both open the new video

### Requirement: Demo poster reflects the current app
The home page demo SHALL show a poster image generated from the same recording as the configured video, with dimensions declared to avoid layout shift.

#### Scenario: Poster shown before playback
- **WHEN** a visitor views the home page demo section without starting the video
- **THEN** the poster shows the current CGS interface, not an older screenshot

### Requirement: Demo video is described for search engines and agents
The home page SHALL include `VideoObject` structured data for the demo, with its name, description, thumbnail, upload date, duration, and YouTube URLs, all matching the configured video.

#### Scenario: Structured data matches the video
- **WHEN** the home page is fetched without running JavaScript
- **THEN** its server-rendered HTML contains `VideoObject` data whose URLs use the configured video ID

### Requirement: Demo section works without JavaScript
The demo section SHALL keep a working link to the video on YouTube when JavaScript is unavailable.

#### Scenario: JavaScript disabled
- **WHEN** a visitor with JavaScript disabled selects the demo poster
- **THEN** the browser opens the configured video on YouTube

### Requirement: Embedded playback and publication stay consistent
The enhanced player SHALL use the same configured video as both links. Publication and rollback MUST update the video metadata and corresponding poster together.

#### Scenario: Playback with JavaScript
- **WHEN** the configured ID changes and a visitor activates the poster with JavaScript enabled
- **THEN** the privacy-enhanced YouTube player loads that ID and both original links and structured data refer to it

#### Scenario: Restore a previous recording
- **WHEN** the previous publication is restored
- **THEN** playback, links, title, description, upload date, duration and poster all match that recording
