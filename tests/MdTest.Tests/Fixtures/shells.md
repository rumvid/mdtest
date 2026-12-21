<!-- mdtest: run session=one cwd=temp -->
~~~bash
mkdir sub
cd sub
export VALUE=hello
printf started
~~~

<!-- mdtest: run session=one expect-stderr-contains="error" -->
~~~bash
echo "$VALUE ${PWD##*/}"
echo error >&2
~~~

<!-- mdtest: expect -->
~~~text
hello sub
~~~

<!-- mdtest: run session=two -->
~~~pwsh
$env:VALUE='world'
~~~

<!-- mdtest: run session=two expect-contains=world -->
~~~pwsh
Write-Output $env:VALUE
~~~

<!-- mdtest: run session=three os=windows -->
~~~cmd
set VALUE=works
~~~

<!-- mdtest: run session=three os=windows expect-contains=works -->
~~~bat
echo %VALUE%
~~~

<!-- mdtest: run expect-exit=3 -->
~~~sh
exit 3
~~~
