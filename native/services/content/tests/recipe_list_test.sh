#!/usr/bin/env bash
# SPDX-License-Identifier: MIT
# kiln.content / kiln.gameplay: a workshop's recipe list as the running game's code has it (recipe_list_test.cpp over
# recipe_list.h), on the host.
set -euo pipefail
here=$(cd "$(dirname "$0")" && pwd)
: "${KILN_OUT:?set KILN_OUT to the build directory}"
out=$KILN_OUT/content-tests
mkdir -p "$out"
echo "== recipe-list-test (host)"
g++ -std=c++20 -O1 -g -Wall -Wextra -fsanitize=address,undefined -fno-sanitize-recover=undefined \
    -I"$here/../../../core/abi" "$here/recipe_list_test.cpp" -o "$out/recipe-list-test"
"$out/recipe-list-test"
