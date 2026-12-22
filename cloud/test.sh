# רץ בתוך סביבת הדמה של Firebase. שני החלקים לא תלויים זה בזה, ולכן במקביל
cd "$(dirname "$0")/.."
(cd phone && node test/e2e.mjs "$1") & a=$!
dotnet test --no-build tests/Cloud.Tests & b=$!
wait $a; ra=$?; wait $b; rb=$?
echo "phone=$ra cloud=$rb"; exit $((ra + rb))
