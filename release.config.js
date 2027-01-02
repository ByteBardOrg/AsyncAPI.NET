module.exports = {
  branches: [
    "vnext",
    {
      name: "v4",
      range: "4.x",
    },
    {
      name: "v3",
      range: "3.x",
    },
    {
      name: "v2",
      range: "2.x",
    },
  ],
  plugins: [
      "@semantic-release/commit-analyzer",
      "@semantic-release/release-notes-generator", 
     [
       "@semantic-release/changelog",
       {
         "changelogFile": "CHANGELOG.md"
       }
     ],
   ]
}
