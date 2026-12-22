module.exports = {
  branches: ["main"],

  plugins: [
    // 1. Decide version bump
    [
      "@semantic-release/commit-analyzer",
      {
        preset: "conventionalcommits",
        releaseRules: [
          { type: "docs", release: false },
          { type: "refactor", release: false },
          { type: "test", release: false },
          { type: "chore", release: false },
          { type: "ci", release: false }
        ]
      }
    ],

    // 2. Generate changelog
    [
      "@semantic-release/release-notes-generator",
      {
        preset: "conventionalcommits",
        presetConfig: {
          types: [
            // Only what people who use the app would notice
            { type: "feat", section: "Features" },
            { type: "fix", section: "Bug Fixes" },
            { type: "perf", section: "Faster" },
            { type: "revert", section: "Reverted" },
            { type: "docs", hidden: true },
            { type: "refactor", hidden: true },
            { type: "test", hidden: true },
            { type: "chore", hidden: true },
            { type: "ci", hidden: true }
          ]
        }
      }
    ],

    // 3. Write CHANGELOG.md
    [
      "@semantic-release/changelog",
      {
        changelogFile: "CHANGELOG.md"
      }
    ],

    // 4. Publish GitHub release
    "@semantic-release/github",

    // 5. Commit changelog back to repo
    [
      "@semantic-release/git",
      {
        assets: ["CHANGELOG.md", "package.json", "package-lock.json"],
        message: "chore(release): ${nextRelease.version} [skip ci]"
      }
    ]
  ]
};