# Task 5 report

Removed windows/ and config/windows/; firstboot.sh no longer writes windows/edition.txt, lang.txt (CTRL-Z partition kept, formatted only); .gitignore Windows-mode block removed; both READMEs: Windows mode replaced by "At the workshop PC: /ctrlz" (prerequisites, install, use, 3 methods, bench safety), sommaire, intro, layout, status.

Checks: git grep (outside docs/) empty; bash -n firstboot.sh OK; unittest 48 OK (5 skipped); anchors #au-poste-de-latelier--ctrlz / #at-the-workshop-pc-ctrlz; headings "Créer une clé"/"Creating a key" unchanged.
