# Vocabula: Working with Git

A step-by-step guide to getting set up and making a change, for someone new to this repository.  `CONTRIBUTING.md` in the repository root explains the rules; this guide gives the commands.  Designated Driver, the desktop tool that set this repository up, has a button for each of these steps; the commands are what it runs.

All commands are for PowerShell on Windows.  Unless a step says otherwise, run them from the repository folder (the `Vocabula` folder the clone creates).

## 1. Before you start

You need:

- A GitHub account with access to `paulfilkin/vocabula`.  For a private repository, ask @paulfilkin for the **Write** role.
- Permission to install software on your PC.

## 2. One-off setup

Do this once on each PC you work on.

**Install Git and the GitHub CLI**, and the .NET tools if you don't have them.

```powershell
winget install Git.Git GitHub.cli
```

Close and reopen PowerShell afterwards so the new commands are found.

**Sign in to GitHub.**  Choose GitHub.com, HTTPS, and "Login with a web browser".  You enter a one-time code in the browser.

```powershell
gh auth login
```

**Let Git use that sign-in**, so pushes and pulls don't ask for a password:

```powershell
gh auth setup-git
```

Only if you will change the automatic checks in `.github\workflows`, add the permission for that too:

```powershell
gh auth refresh -h github.com -s workflow
```

**Set the name and email on your commits.**  Use your GitHub no-reply address so your own email isn't published in the history.  The first command prints the address; paste it into the third.

```powershell
gh api user --jq '"\(.id)+\(.login)@users.noreply.github.com"'
```

```powershell
git config --global user.name "Your Name"
```

```powershell
git config --global user.email "PASTE-THE-ADDRESS-HERE"
```

**Two safety settings.**  The first stops `git pull` making unexpected merge commits; the second tidies away branches that were deleted on GitHub.

```powershell
git config --global pull.ff only
```

```powershell
git config --global fetch.prune true
```

**Get the code.**  Go to the folder where you keep projects, then clone and enter the repository:

```powershell
gh repo clone paulfilkin/vocabula
```

```powershell
cd Vocabula
```

**Turn on the repository's hooks.**  They check your commit messages and stop a push to `main` by mistake.  This setting is per clone.

```powershell
git config core.hooksPath .githooks
```

**Check it works.**  Run the checks; they should pass.

```powershell
dotnet build "vocabula\Vocabula.csproj" -warnaserror
```

## 3. Before you start each piece of work

1. Choose the issue you'll work on.  Every change starts from an issue; see `CONTRIBUTING.md` section 2 for when one is ready.  To list the open issues, or open one in the browser:

   ```powershell
   gh issue list
   ```

   ```powershell
   gh issue view 42 --web
   ```

   Assign it to yourself so nobody else starts the same work (42 is the issue number):

   ```powershell
   gh issue edit 42 --add-assignee "@me"
   ```

   Then move its card to **In Progress** on the [project board](https://github.com/users/paulfilkin/projects/11).

   If the work has no issue yet, open one and choose the **Feature** or **Bug** form:

   ```powershell
   gh issue create --web
   ```

2. Check where you are:

   ```powershell
   git status
   ```

   It should say "On branch main" and "nothing to commit, working tree clean".  If it doesn't, see section 8.

3. Get the latest code from GitHub:

   ```powershell
   git switch main
   ```

   ```powershell
   git pull
   ```

4. Make a branch for the issue: `feature/...` for something new, `fix/...` for a bug, `docs/...` for documentation only, `chore/...` for tooling and maintenance, followed by the issue number and a short description.

   ```powershell
   git switch -c feature/42-short-description
   ```

You can't push to `main`: every change goes through a branch and a pull request.

## 4. While you work

| To | Run |
|---|---|
| Run the checks | `dotnet build "vocabula\Vocabula.csproj" -warnaserror` |
| See which files you changed | `git status` |
| See the changes themselves | `git diff` |
| Save a step as a commit | `git add -A`, then `git commit -m "Add feedback export"` |
| Send the branch to GitHub the first time | `git push -u origin feature/42-short-description` |
| Send later commits | `git push` |

Commit in small steps and push whenever you stop work, so your work isn't only on your PC.  Commit messages start with a short summary in the imperative ("Add", "Fix", "Update"); see `CONTRIBUTING.md` section 6.  The `commit-msg` hook tells you when a message breaks the rules.

Before you open a pull request, run the checks.

## 5. Opening a pull request

1. Push your latest commits:

   ```powershell
   git push
   ```

2. Open the pull request in the browser, where the template's checklist appears:

   ```powershell
   gh pr create --web
   ```

   Under **Issue**, complete `Closes #` with your issue number, for example `Closes #42`, so the merge closes the issue.  Fill in what changed and why, how you tested it, tick the checklist, and say whether you used an AI assistant.  Then click **Create pull request**.

3. The automatic checks, **Build and test** and **Guard**, start by themselves.  To watch them from PowerShell:

   ```powershell
   gh pr checks --watch
   ```

   Or open the pull request on GitHub and look at the **Checks** tab.

## 6. Review and merge

- If a check fails, open its log (the **Checks** tab, or **Details** next to the check), fix the problem on your branch, commit and push.  The checks run again by themselves.
- The pull request then waits for approval.  "Review required" is normal until then.
- Answer every review comment, with a change or a reply, and click **Resolve conversation**.
- Once it's approved and the checks are green, the reviewer merges it with **Squash and merge**.  Your branch is deleted on GitHub automatically, the issue is closed and its card moves to **Done**.

To see the state of your pull request at any time:

```powershell
gh pr view --web
```

## 7. After your pull request is merged

Go back to `main`, get the merged result, and delete your local branch:

```powershell
git switch main
```

```powershell
git pull
```

```powershell
git branch -D feature/42-short-description
```

The capital `-D` is needed because squash merging makes Git think the branch wasn't merged.  Start your next piece of work from section 3.

## 8. Common situations

| Situation | What to do |
|---|---|
| You made changes or commits while on `main` and want to keep them | `git switch -c feature/name`.  The changes and commits move to the new branch.  If you committed on `main`, put it back with `git branch -f main origin/main`.  Designated Driver's Fix a problem does both. |
| You want to throw away changes to a file | `git restore <file>`, or `git restore .` for everything.  This can't be undone. |
| You want to undo your last commit (not yet pushed) but keep the changes | `git reset --soft HEAD~1` |
| GitHub says your branch is out of date with `main` | `gh pr update-branch`, then `git pull` on your branch. |
| Git refuses your push because GitHub has commits you don't have | Your branch on GitHub moved without your copy: an update from `main` on GitHub, someone else's push, or your own from another PC.  `git fetch`, then `git merge origin/feature/name`, then `git push`.  Designated Driver's Save and share counts those commits before you push and has **Pull from GitHub**. |
| Updating brings a conflict | `git status` lists the files.  In each, keep the right lines and remove the `<<<<<<<`, `=======` and `>>>>>>>` markers.  Then `git add -A`, `git commit` and `git push`. |
| The `pre-push` hook refuses your push | You are on `main`.  Make a branch (first row) and push that. |
| The `commit-msg` hook refuses your message | It says which rule was broken.  `git commit` again with a better message. |
| A push is refused about `workflow` scope | You changed `.github\workflows`.  Run the `gh auth refresh` command from section 2. |
| You work on two PCs | Push your branch before you leave one.  On the other: `git fetch`, `git switch feature/name`, `git pull`.  Designated Driver's Tidy up has **Fetch and switch** for the branch of an open pull request that isn't on this PC yet. |
| You want to go back to a branch you already have | `git switch feature/name`, with your changes committed first.  Designated Driver's Tidy up has **Switch** on each local branch. |
| You want to try someone else's pull request | `gh pr list`, then `gh pr checkout <number>`.  Go back with `git switch main`. |
| One of several open pull requests has been merged | Bring `main` into the others before you merge the next; see section 9. |

## 9. Several pull requests at once

Every branch starts from `main` as it was when the branch was made.  When two pull requests change the same lines, the one merged second conflicts with `main` and can't be merged until the conflict is resolved.  These habits keep that rare, and quick when it happens.

**Keep few open.**  Merge one before you start the next where you can.  Keep each pull request small and to one issue, so it is merged before others build up around it.

**Look before you start.**  Check which files the open pull requests change.  Designated Driver's Status screen names the pull requests that change the same files.  From PowerShell, list the files one pull request changes (42 is its number):

```powershell
gh pr diff 42 --name-only
```

If your issue needs files an open pull request changes, merge that one first, or expect a conflict.

**Merge one at a time,** in number order unless one depends on another; then merge that other one first.

**After each merge, bring `main` into the rest,** and let their checks pass before you merge the next.  Any conflict then comes up against what is already merged, one at a time.  Designated Driver's Tidy up screen has a card that does this for all your branches, and after a merge on Review a line names them with a button that does the same.  Both leave you on `main`; Tidy up's **Switch** takes you back to a branch.  From PowerShell, for each branch:

```powershell
git fetch
```

```powershell
git switch feature/43-short-description
```

```powershell
git merge origin/main
```

```powershell
git push
```

**Bring `main` into a long-lived branch often,** every day or two, so each conflict is small.

**Expect conflicts where everyone adds.**  The end of a document's notes, a changelog's unreleased heading and the end of a strings file are where most changes add a line, so two open pull requests often both add there.  The conflict shows both additions; keep both, `main`'s first, and remove the markers.  Designated Driver does this for you: Tidy up's update keeps both by itself, and Fix a problem offers **Keep both** on each such file.

**Read what each side did before you choose.**  Where one side changed or removed lines, Tidy up's update undoes the merge and says, for each file, what `main` did and what your branch did.  Look for "still has the old copy": one side rewrote a paragraph and the other added a paragraph next to the old version of it.  Keep the rewritten paragraph and the added one, not the old copy, or the stale text comes back.  Resolve it on the branch with Fix a problem, whose Conflict card shows the same words, or hand it to the Claude Code session that works on the branch; with Auto-fix on for the pull request in the Claude desktop app, it merges `main` in and resolves the conflict by itself.

**One tool at a time in a checkout.**  While Claude Code or another tool is resolving a merge in a folder, don't switch branches or run Tidy up there.  Tidy up's update stops by itself when it finds uncommitted changes or a merge under way.

**Someone else's conflict is theirs to resolve.**  On Review, a pull request in conflict that isn't yours offers **Ask the author to update**, which posts a comment; only the author's clone or session can resolve it.

**Change only what you mean to.**  A Markdown paragraph is usually one line, so two edits anywhere in the same paragraph conflict.  Don't rewrap a paragraph or reword sentences your change doesn't need.

## 10. Working with others

With collaborators, or with more than one Claude Code session, most trouble comes from two pieces of work in the same files or the same folder at once.  These habits keep each piece of work apart.

**One issue, one branch, one pull request.**  Don't put two issues on one branch, even small ones that touch the same files.  Each pull request is then one commit on `main` that can be reviewed, reverted or traced back to its issue on its own.

**Say what you are working on before you start.**  Check the board's **In Progress** column and the open pull requests, then assign the issue to yourself and move its card, so nobody starts the same work.  Designated Driver's Start work does both and says who else has the issue.

**Work in sequence where you can.**  Merge one branch before you start the next.  Run two at once only when they change different files (section 9, "Look before you start").  A branch that waits behind another one changing the same files only gathers conflicts.

**Keep branches short.**  Small issues, merged within days.  A branch open for weeks drifts from `main`, and Guard fails a pull request more than 10 commits behind it.

**Never change someone else's branch.**  Don't push to it, rebase it or close its pull request.  If it is behind `main` or in conflict with it, ask the author: Designated Driver's Review has **Ask the author to update**, which posts a comment.  Updating it yourself makes you its last pusher, and under some rules you can't then approve it.

**Never rewrite history others have seen.**  Bring `main` into a pushed branch by merging, never by rebasing, and never force-push.

**One tool per folder.**  A folder has one branch checked out at a time, so two tools in one folder, you and a Claude Code session or two sessions, switch branches under each other.  Give each piece of work that runs alongside another its own worktree, a second folder on the same clone:

```powershell
git worktree add ..\Vocabula-43 -b feature/43-short-description origin/main
```

Work and commit in that folder as usual.  Once the pull request is merged, remove it; Designated Driver's Tidy up does this before it deletes a merged branch.

```powershell
git worktree remove ..\Vocabula-43
```

**Hand over when you stop.**  Push the branch, and comment on the issue with what is done, what is left and anything decided, so the next person, or the next session, starts from there.

## 11. Working with Claude Code

Claude Code can run these steps for you.  Tell it to follow `CONTRIBUTING.md`, and to propose each commit message and wait for your approval.  Section 8 of `CONTRIBUTING.md` tells it when to stop and ask you first, following section 10 here.  Some prompts that work:

- Starting: "Read issue 42, check git status, pull main, then create a branch for it."
- Before a second piece of work: "Check the open pull requests and branches for files issue 43 would change, and tell me whether to wait or use a worktree."
- Finishing: "Run the checks, propose a commit message, and once I approve it, push the branch and open a pull request with the template filled in and Closes #42."
- After a merge: "Switch to main, pull, and delete my local branch."

You are still responsible for every line it writes: read the changes before you commit them.
