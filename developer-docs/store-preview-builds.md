# Store Preview Builds

Pull requests from `develop` to `main` publish preview builds, much like TestFlight and the Google Play beta track. The `Test, Build, and Deploy with GameCI` workflow (`.github/workflows/main.yml`) handles each store this way:

| Store | Preview channel | Automated? |
|---|---|---|
| Mac App Store | TestFlight | Yes. `deployToMacTestFlight` verifies the signed build and checks the PR head before upload. |
| Microsoft Store | Package flight | Yes. `deployToMicrosoftStore` runs `msstore publish --flightId`. |
| Amazon Appstore | Live App Testing (LAT) | Partly. `deployToAmazon` builds the signed APK; you upload it to LAT. |

Published releases still go to the public listings.

## macOS TestFlight

Only a same-repository `develop` PR to `main` triggers the Mac preview. Manual runs do not upload to Mac TestFlight, even for commits associated with an open PR. Unity runs separately from signing. The signing runner provisions credentials before downloading the unsigned app by artifact ID. Both signing and preview upload check out a pinned tools revision; update both pins together after reviewing changes to Fastlane, dependencies, and preview guards. Protect workflow edits and access to repository secrets independently: a checkout pin cannot stop someone authorized to replace the workflow itself.

The Mac build uses the same encrypted Match repository and App Store Connect API credentials as iOS. Match needs write access to store the Mac installer certificate and macOS App Store profile. It requests replacements for expired identities; the old `APPLE_INSTALLER_CERTIFICATE` and `APPLE_INSTALLER_PASSWORD` secrets are no longer used. If issuance fails, check API key permissions, certificate limits and the repository deploy key before retrying. Do not revoke the shared Apple Distribution identity to troubleshoot an installer failure.

The preview job uploads the existing `.pkg` without submitting it for public review. Check processing and tester group access under macOS in App Store Connect → TestFlight.

Before resetting distribution certificates, pause concurrent Apple builds. After an authorized reset, sync iOS first, then run the Mac build to restore Mac-specific signing assets. Confirm both preview uploads before releasing. Steam and release archives consume the same signed Mac build, so a Match outage also blocks those artifacts; retry after restoring access rather than publishing unsigned replacements.

## Microsoft Store package flight

One-time setup:

1. In Partner Center, open the Card Game Simulator app (`9N96N5S4W3J0`) and choose **Package flights > New package flight**. The Package flights section only appears once the app has a published submission.
2. Name the flight `Preview`. Create a known user group, for example `CGS Preview`, add the Microsoft account email of each tester, select the group, and save.
3. Partner Center then opens a draft submission for the new flight. Do not add packages to it. Delete that draft instead: open the flight's in-progress submission and choose **Delete**. The Store CLI cannot upload into a submission created in Partner Center, and it fails with "Retrieved a submission that was created in Partner Center". If someone later starts a flight submission in Partner Center, delete it the same way before the next preview publish.
4. Copy the flight ID. Either take it from the flight's Partner Center URL, or run `msstore flights list 9N96N5S4W3J0` with the CLI configured for the same seller.
5. Add the flight ID to the repository as the Actions secret `MICROSOFT_STORE_FLIGHT_ID`. If the secret is missing, the flight step fails with a clear error.

Each develop→main PR (and each later push to `develop` while that PR is open) submits the `.msixupload` to the flight. Flight submissions go through certification just like releases, so a build can take hours to reach testers. If a submission fails because the previous flight submission is still in certification, wait for it to finish or cancel it in Partner Center, then re-run the job.

To test, sign in to the Microsoft Store on Windows with an account from the group. The store offers the flight build as an update when it is newer than the installed version. The Store never downgrades an installation. A tester who already has a newer public build gets nothing until the next develop→main PR publishes a newer flight package.

Flight members always get the flight's packages, never the public submission, even after a release ships with a higher version. Testers stay on the last preview build until the next develop→main PR updates the flight. To return a tester to public releases, remove them from the flight group. Once a higher-version public package is available, they get it as an update.

Deleting the flight also returns all testers to public releases, but `MICROSOFT_STORE_FLIGHT_ID` would still hold the deleted flight's ID, and the next preview publish would fail. Before the next develop→main PR, create a new flight, copy its ID, and update the secret.

## Amazon Live App Testing

Amazon's App Submission API can only create edits that go live; it has no Live App Testing endpoints. CI therefore cannot put a build into LAT.

One-time setup:

1. In the Amazon Developer Console, open **Tools & Services > Tester Management**. Create a tester group, for example `CGS Preview`, and add the Amazon account email of each tester.
2. Open Card Game Simulator > **Live App Testing > Create new test**. Copy the details from the latest release, select the tester group, upload an APK, and submit the test.

For each develop→main PR:

1. Open the workflow run. The **Deploy to Amazon** job summary links to the run's artifacts.
2. Download the **Android.apk** artifact and unzip it.
3. In Live App Testing, add a new version to the existing test, upload the APK, and submit the test.

Testers accept the email invitation and install the build through the Amazon Appstore on a Fire tablet or Fire TV. Amazon removed the Appstore from other Android devices in 2025.
