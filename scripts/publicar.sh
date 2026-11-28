#!/usr/bin/env bash
set -euo pipefail
OWNER=$(gh api user --jq .login)
NAME=ara-macao-sc603
if ! gh repo view "$OWNER/$NAME" >/dev/null 2>&1; then
 gh repo create "$NAME" --private --description "Arquitectura Ara Macao SC603" --source=. --remote=origin --push
else
 printf 'El repositorio ya existe. Revise su contenido antes de vincularlo.\n'
 exit 1
fi
printf 'Repositorio creado: https://github.com/%s/%s\n' "$OWNER" "$NAME"
