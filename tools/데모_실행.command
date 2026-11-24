#!/bin/zsh
set -eu
repo="${0:A:h:h}"
cd "$repo"
if ! command -v python3 >/dev/null; then
  print "Python 3.10 이상을 설치한 뒤 실행해 주세요."; exit 1
fi
print "브라우저에서 판매자 화면을 열면 이 터미널에 표시되는 판매자 키를 입력해 주세요."
print "종료하려면 Control+C를 누르세요."
python3 server/demo.py "$@" --open

