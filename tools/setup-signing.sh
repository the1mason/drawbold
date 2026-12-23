#!/bin/bash
# SPDX-License-Identifier: GPL-3.0-or-later
#
# Creates the self-signed "Drawbold Development" code-signing certificate in the login Keychain (D12).
# macOS ties the Screen Recording and Accessibility grants to the signing identity, so every build
# must use the same one. Run once per machine.
#
# The private key is created in a temporary folder that only this user can read, imported into the
# Keychain as non-extractable, and the folder is deleted when the script ends.
set -euo pipefail

name="Drawbold Development"
keychain="$HOME/Library/Keychains/login.keychain-db"

if security find-certificate -c "$name" "$keychain" >/dev/null 2>&1; then
    echo "Certificate \"$name\" already exists."
    exit 0
fi

dir="$(mktemp -d)"
trap 'rm -rf "$dir"' EXIT
umask 077

cat >"$dir/cert.conf" <<EOF
[req]
distinguished_name = dn
x509_extensions = ext
prompt = no
[dn]
CN = $name
[ext]
basicConstraints = critical, CA:false
keyUsage = critical, digitalSignature
extendedKeyUsage = critical, codeSigning
EOF

# The system LibreSSL writes a PKCS#12 file that the Keychain can read; Homebrew's OpenSSL may not.
password="$(/usr/bin/openssl rand -hex 16)"
/usr/bin/openssl req -x509 -newkey rsa:2048 -nodes -days 3650 -config "$dir/cert.conf" \
    -keyout "$dir/key.pem" -out "$dir/cert.pem" 2>/dev/null
/usr/bin/openssl pkcs12 -export -name "$name" -inkey "$dir/key.pem" -in "$dir/cert.pem" \
    -out "$dir/identity.p12" -passout "pass:$password"
security import "$dir/identity.p12" -k "$keychain" -P "$password" -x -T /usr/bin/codesign

# Trust it for code signing only, for this user only. macOS asks for the login password.
security add-trusted-cert -r trustRoot -p codeSign -k "$keychain" "$dir/cert.pem"

echo "Created \"$name\". On the first build, choose Always Allow when codesign asks for the key."
