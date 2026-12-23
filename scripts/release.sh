#!/usr/bin/env bash
# release.sh <file>...: puts files on this run's release, where they can be fetched
set -e
gh release view "$TAG" >/dev/null 2>&1 || gh release create "$TAG" --prerelease --title "$TAG" --notes "Build ${GITHUB_RUN_NUMBER} of ${GITHUB_SHA}" --target "$GITHUB_SHA" || sleep 5
gh release upload "$TAG" "$@" --clobber
