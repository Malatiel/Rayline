# Pre-release checklist

Use this checklist for a release candidate such as `v1.2.3-rc.1` or
another pre-release such as `v1.2.3-beta.2`. Both clients ship on the
same GitHub pre-release.

## Prepare the candidate

- Set `CFBundleShortVersionString` in `App/Info.plist` to the numeric
  version, for example `1.2.3`. Increment `CFBundleVersion`. Keep the
  pre-release suffix on the tag.
- Move the relevant changes from `Unreleased` to a candidate entry in
  [CHANGELOG.md](../CHANGELOG.md). Describe platform-specific limitations.
- Confirm the candidate tag is unused locally and remotely. Check the
  release commit and review all outgoing changes for secrets, proxy links,
  credentials, private logs and local files.

## Verify before tagging

1. Complete the [local checks](RELEASE_CHECKLIST.md#local-checks) on both
   platforms. For the Windows package use the candidate version without
   the leading `v`, for example `1.2.3-rc.1`.
2. Run **Build & Release** manually on the candidate commit. This rehearsal
   uses `1.2.3` from the plist in the example above. Only a tag push includes
   the suffix and publishes the pre-release.
3. Check both macOS architectures and the Windows x64 package against
   the [six expected assets](RELEASE_CHECKLIST.md#release-checklist).
   [Verify each checksum](RELEASE_CHECKLIST.md#verify-the-packages).
4. Record the platform, architecture, build and scope of manual testing
   separately from automated results. Use the
   [macOS GUI checklist](MANUAL_GUI_CHECKLIST.md) for manual review.
   Keep screenshots and logs free of credentials or personal data.

## Verify the published candidate

- After approval, push the specific candidate tag. Confirm that the
  version check, privacy scan, Swift tests, Windows tests, all three builds
  and final archive checks succeeded.
- Confirm one release exists for the tag and is marked **Pre-release**.
  Check that it includes all three ZIPs and the three corresponding
  `.sha256` files. Repeat checksum verification on the published files.
- Confirm that macOS packages use the numeric plist version and bundle
  sing-box. Check notarization status. The Windows client should carry
  the full candidate product version and include the .NET runtime.
  Windows users obtain sing-box separately through the verified download
  or a local selection.
- Check the notes for testing status, installation guidance on both
  platforms, traffic coverage and a warning to keep subscription URLs private.

Do not promote a candidate with a failed test, missing or mismatched asset,
privacy issue or blocking manual finding. Address failures before tagging
the stable release.
