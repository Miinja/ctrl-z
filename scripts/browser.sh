#!/usr/bin/env bash
# Browser for the Claude sign-in and the Wi-Fi page: full screen on the console, from
# memory only. Claude Code starts it through $BROWSER with the sign-in address (see
# session.sh).
#
# For Claude it returns at once, because Claude waits for it. The browser closes by itself once the
# sign-in is stored; closing it by hand falls back on Claude's link and code.
set -u

# browser.sh --show <page> <file>: any page of ours, waits; closes once the file exists.
if [ "${1:-}" = "--show" ]; then
  mode=show; page="$2"; signal="$3"
else
  # Any other link would cover the session's screen: let Claude show the address instead.
  case "${1:-}" in
    https://*/oauth/authorize\?*) ;;
    *) exit 1 ;;
  esac
  mode=signin; signal="$HOME/.claude/.credentials.json"
fi
command -v cage >/dev/null && command -v firefox-esr >/dev/null || exit 1

# In memory (tmpfs): neither the claude.ai cookies nor a mailbox opened for a sign-in
# link must reach the key's persistence.
lang=fr; [ "${RECOVERY_LANG:-}" = en ] && lang=en
umask 077
dir="$(mktemp -d "${XDG_RUNTIME_DIR:-/run/user/$(id -u)}/ctrl-z-browser.XXXXXX")" || exit 1
mkdir "$dir/profile"
cat > "$dir/profile/user.js" <<'EOF'
user_pref("browser.aboutwelcome.enabled", false);
user_pref("browser.shell.checkDefaultBrowser", false);
user_pref("datareporting.policy.dataSubmissionEnabled", false);
user_pref("signon.rememberSignons", false);
user_pref("browser.cache.disk.enable", false);
user_pref("intl.accept_languages", "fr, en");
EOF
[ "$lang" = en ] && sed -i 's/"fr, en"/"en, fr"/' "$dir/profile/user.js"

export XKB_DEFAULT_LAYOUT="${RECOVERY_KEYMAP:-us}" XKB_DEFAULT_VARIANT=""
case "$XKB_DEFAULT_LAYOUT" in
  *-*) XKB_DEFAULT_VARIANT="${XKB_DEFAULT_LAYOUT#*-}"; XKB_DEFAULT_LAYOUT="${XKB_DEFAULT_LAYOUT%%-*}" ;;
esac
# Software drawing: works on any screen the kernel can drive, without a 3D driver.
export WLR_RENDERER=pixman MOZ_ENABLE_WAYLAND=1

if [ "$mode" = signin ]; then
  page="file://$(dirname "$(readlink -f "$0")")/signin.html#$lang&$(cat /usr/share/ctrl-z/version 2>/dev/null)&$1"
fi
touch "$dir/started"
pkill -x -u "$(id -u)" cage && sleep 1   # a second attempt replaces the first window

run() {
  HOME="$dir" setsid cage -- firefox-esr --no-remote --profile "$dir/profile" "$page" &
  pid=$!
  while kill -0 "$pid" 2>/dev/null; do
    if [ "$signal" -nt "$dir/started" ]; then
      sleep "${CR_BROWSER_DELAY:-2}"
      kill "$pid" 2>/dev/null
      break
    fi
    sleep 1
  done
  wait "$pid"
  rm -rf "$dir"
}
if [ "$mode" = show ]; then
  run </dev/null >/dev/null 2>&1
else
  run </dev/null >/dev/null 2>&1 &
fi
exit 0
