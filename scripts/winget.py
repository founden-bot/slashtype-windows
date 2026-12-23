"""winget.py <version> <sha256> <date>: the three files of Slashtype in microsoft/winget-pkgs, printed as JSON {path: text}"""
import json, sys
V, SHA, DATE = sys.argv[1:4]
I = "OMegaEnterprise.Slashtype"
head = lambda kind: f"# yaml-language-server: $schema=https://aka.ms/winget-manifest.{kind}.1.12.0.schema.json\n\nPackageIdentifier: {I}\nPackageVersion: {V}\n"
foot = lambda kind: f"ManifestType: {kind}\nManifestVersion: 1.12.0\n"
listing = open("store/listing.md").read().split("### Description\n")[1].split("\n### ")[0].strip()
installer = head("installer") + f"""InstallerType: inno
Scope: user
InstallModes:
- interactive
- silent
- silentWithProgress
UpgradeBehavior: install
MinimumOSVersion: 10.0.18362.0
ProductCode: '{{6B2B473E-51A5-4C0F-9D5E-51A574797065}}_is1'
ReleaseDate: {DATE}
AppsAndFeaturesEntries:
- DisplayName: Slashtype
  Publisher: O-mega Enterprise, Inc.
  ProductCode: '{{6B2B473E-51A5-4C0F-9D5E-51A574797065}}_is1'
Installers:
- Architecture: neutral
  InstallerUrl: https://github.com/founden-bot/slashtype-windows/releases/download/v{V}/Slashtype-Setup-{V}.exe
  InstallerSha256: {SHA.upper()}
""" + foot("installer")
locale = head("defaultLocale") + """PackageLocale: en-US
Publisher: O-mega Enterprise, Inc.
PublisherUrl: https://slashtype.co
PublisherSupportUrl: https://slashtype.co
PrivacyUrl: https://slashtype.co/legal/privacy
Author: O-mega Enterprise, Inc.
PackageName: Slashtype
PackageUrl: https://github.com/founden-bot/slashtype-windows
License: Proprietary
LicenseUrl: https://slashtype.co/legal/terms
Copyright: Copyright (c) 2026 O-mega Enterprise, Inc.
ShortDescription: Text expander for Windows. Type a short keyword such as /sig in any app and it becomes the full text.
Description: |-
""" + "\n".join(("  " + l).rstrip() for l in listing.split("\n")) + """
Moniker: slashtype
Tags:
- text-expander
- snippets
- text-expansion
- autotext
- text-shortcuts
- canned-responses
- templates
- productivity
- keyboard
- clipboard
""" + foot("defaultLocale")
base = f"manifests/o/OMegaEnterprise/Slashtype/{V}/{I}"
print(json.dumps({base + ".yaml": head("version") + "DefaultLocale: en-US\n" + foot("version"), base + ".installer.yaml": installer, base + ".locale.en-US.yaml": locale}))
