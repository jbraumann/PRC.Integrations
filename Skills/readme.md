# Agent skills

`prc` is a skill for AI agents that work in Grasshopper, such as Raven, or Claude Code and
other agents with the Rhino MCP server. It teaches them how to build PRC definitions, which
Core to use, the values PRC expects, and how to check a simulation. It uses the Agent Skills
format: a folder with a `SKILL.md`.

To install it, copy the `prc` folder into the agent's skills folder:

- Raven: the account skills folder, `Documents\Raven\<account>\skills`. Raven finds the skill
  after a resource reload, a new chat or a restart.
- Claude Code: `~/.claude/skills/` for every project, or `.claude/skills/` inside a project.
- Other agents that read Agent Skills: their skills folder.

The skill matches the PRC Grasshopper plugin of the same release.
