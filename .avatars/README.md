# アバターごとの設定

コア (このパッケージ) には入れず、アバター用の unitypackage で配る物です。Unity と VPM の zip からは見えないフォルダー (名前が `.` で始まる) に置いています。

- `<キー>/avatar.json` … 名前・必要なコアの版 (coreMin)・unitypackage のファイル名
- `<キー>/Module/` … 定義のスクリプトと asmdef。利用者のプロジェクトでは `Assets/ReFrameMARebuild/<キー>/Editor/` に入る
- `<キー>/Templates/` … ひな形 (.meta つき)。作るときに 1 つのファイル `Templates.bytes` にまとめる

作り方:

```
python .tools/build_avatar_package.py ririka <出力フォルダー> --creator <creator.mjs>
python .tools/build_avatar_package.py ririka <出力フォルダー> --base <前に作ったインストーラーの unitypackage>
python .tools/build_avatar_package.py ririka <出力フォルダー> --no-installer --install <Unity プロジェクト>
```

- インストーラーは anatawa12 氏の VPMPackageAutoInstaller です。コアが coreMin 以上で入っていれば何もせず、無いか古ければ入れます。
- 設定の asmdef は、コアが coreMin 以上で入るまでコンパイルされません (取り込みの順番でエラーにならない)。
- 設定がコアの新しい機能を使うようになったら、avatar.json の coreMin と、asmdef の versionDefines の版を上げます。
