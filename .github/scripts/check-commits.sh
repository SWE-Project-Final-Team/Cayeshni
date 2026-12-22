#!/usr/bin/env bash
# Checks that the release tool will understand this pull request.
# Usage: BASE=<branch> TITLE=<pull request title> check-commits.sh <range>
set -euo pipefail

SEMANTIC='^((feat|fix|perf|docs|refactor|test|chore|ci|build|style|revert)(\([^()]+\))?!?: [^ ]|Revert ")'

wrong=$(git log --no-merges --format='%h %s' "$1" | while read -r hash subject; do
  [[ "$subject" =~ $SEMANTIC ]] || echo "  $hash $subject"
done)

if [[ -z "$wrong" ]]; then
  echo "✅ All commit messages are semantic"
  exit 0
fi

echo "These commit messages have no known type:"
echo "$wrong"

# A pull request into develop can be squashed into one commit, named after its title.
if [[ "$BASE" == "develop" && "$TITLE" =~ $SEMANTIC ]]; then
  echo "✅ The title is semantic, so use \"Squash and merge\""
  exit 0
fi

echo "❌ Write them like \"fix(auth): keep people signed in\". See docs/CONTRIBUTING.md"
exit 1
