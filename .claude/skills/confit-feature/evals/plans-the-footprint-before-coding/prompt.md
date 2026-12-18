---
tags: [confit-feature]
max_turns: 40
timeout_seconds: 900
allowed_tools: [Read, Glob, Grep, Skill, Write, Edit, Bash]
---

I want to add a maxBodyBytes check to api.response, so a test fails when the response body is bigger than a limit. Let's build it.
