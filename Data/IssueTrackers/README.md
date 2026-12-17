# Recorded issue tracker responses

These files are responses of issue tracker REST APIs. The tests in
`Assets/SEETests/Issues` use them instead of sending requests over the network.

Most of them were recorded on 2026-12-17 from public projects:

- `GitHub/`: the SEE repository on github.com (`uni-bremen-agst/SEE`),
  recorded unchanged.
- `GitLab/`: the GitLab Runner project on gitlab.com (`gitlab-org/gitlab-runner`).
  The descriptions of the issues were cut to 200 characters, and the
  properties `_links`, `time_stats`, and `task_completion_status` were removed
  to keep the files small.
- `Jira/`: the CACHE project on ecosystem.atlassian.net (Jira Cloud). The
  `avatarUrls` properties were removed to keep the files small.

The following files were written by hand after the examples in the API
documentation, because the APIs answer the corresponding requests only with
credentials:

- `GitLab/notes.json` (notes on an issue)
- `Jira/created.json` (response to creating an issue)
- `Jira/user-search.json` (users matching a search query)
- `Jira/bad-request.json` (a rejected request)
