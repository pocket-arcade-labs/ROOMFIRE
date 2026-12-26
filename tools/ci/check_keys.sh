#!/usr/bin/env bash
# Looks whether the keys of both stores, kept as GitHub Secrets, are what docs/store/README.md asks for (build.yml, first job).
# A slip in one of them would otherwise show an hour later, in the words of some tool. Nothing of a key is ever printed.
# A key that is not there yet is no fault. With "strict" (a run for the stores) a wrong one ends the run, else it is only said.
set -uo pipefail

PATH="${JAVA_HOME:+$JAVA_HOME/bin:}$PATH"
W=$(mktemp -d)
trap 'rm -rf "$W"' EXIT
wrong=0
no() { echo "::$([ "${1:-}" = strict ] && echo error || echo warning)::$2"; wrong=1; }
MODE=${1:-}

if [ -n "${ANDROID_KEYSTORE_BASE64:-}" ]; then
  if ! printf '%s' "$ANDROID_KEYSTORE_BASE64" | base64 -d > "$W/key" 2> /dev/null; then
    no "$MODE" "ANDROID_KEYSTORE_BASE64 is not a file in base64"
  elif ! keytool -list -keystore "$W/key" -storepass:env ANDROID_KEYSTORE_PASS > "$W/names" 2>&1; then
    no "$MODE" "ANDROID_KEYSTORE_PASS does not open the keystore in ANDROID_KEYSTORE_BASE64"
  elif ! keytool -list -keystore "$W/key" -storepass:env ANDROID_KEYSTORE_PASS -alias "${ANDROID_KEYALIAS_NAME:-}" > /dev/null 2>&1; then
    no "$MODE" "the keystore has no key called what ANDROID_KEYALIAS_NAME says"
  elif ! keytool -certreq -keystore "$W/key" -storepass:env ANDROID_KEYSTORE_PASS -alias "$ANDROID_KEYALIAS_NAME" \
      -keypass:env ANDROID_KEYALIAS_PASS -file "$W/asked" > /dev/null 2>&1; then
    no "$MODE" "ANDROID_KEYALIAS_PASS does not open the key"
  else echo "Google Play's upload key: can be used"; fi
else echo "Google Play's upload key: not there yet"; fi

if [ -n "${PLAY_SERVICE_ACCOUNT_JSON:-}" ]; then
  if printf '%s' "$PLAY_SERVICE_ACCOUNT_JSON" | jq -e '.type == "service_account" and (.client_email | test("@")) and
      (.private_key | startswith("-----BEGIN PRIVATE KEY-----"))' > /dev/null 2>&1; then echo "Google Play's service account: can be used"
  else no "$MODE" "PLAY_SERVICE_ACCOUNT_JSON is not the JSON file of a service account's key"; fi
else echo "Google Play's service account: not there yet"; fi

if [ -n "${APPSTORE_CONNECT_KEY_P8:-}${APPSTORE_CONNECT_KEY_ID:-}${APPSTORE_CONNECT_ISSUER_ID:-}${IOS_TEAM_ID:-}" ]; then
  before=$wrong; wrong=0
  printf '%s' "${APPSTORE_CONNECT_KEY_P8:-}" | openssl pkey -noout 2> /dev/null \
    || no "$MODE" "APPSTORE_CONNECT_KEY_P8 is not the whole text of the .p8 file, with its lines BEGIN and END on their own"
  [[ "${APPSTORE_CONNECT_KEY_ID:-}" =~ ^[A-Z0-9]{10}$ ]] || no "$MODE" "APPSTORE_CONNECT_KEY_ID is not a key's ten capital letters and digits"
  [[ "${APPSTORE_CONNECT_ISSUER_ID:-}" =~ ^[0-9a-f]{8}(-[0-9a-f]{4}){3}-[0-9a-f]{12}$ ]] \
    || no "$MODE" "APPSTORE_CONNECT_ISSUER_ID is not like 12345678-1234-1234-1234-123456789012"
  [[ "${IOS_TEAM_ID:-}" =~ ^[A-Z0-9]{10}$ ]] || no "$MODE" "IOS_TEAM_ID is not the ten capital letters and digits under Membership"
  [ $wrong = 1 ] || { echo "App Store Connect's key: can be used"; wrong=$before; }
else echo "App Store Connect's key: not there yet"; fi

[ $wrong = 0 ] || [ "$MODE" != strict ]
