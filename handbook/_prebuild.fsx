// _prebuild.fsx — 构建前脚本：把「随构建变化、但模板不该自己算」的值注入站点上下文。
// 这里注入的值在模板中以 `site.*` 访问，例如页脚的 {{ site.revision }}。

// 版权年份：每次构建取当前年份，不必手改。
addGlobal "buildYear" (System.DateTime.UtcNow.Year)

// 手册标注「依据哪个提交的代码整理」：CI 是 checkout 到的 HEAD，本地是当前 HEAD。
let revision = exec "git" [ "rev-parse"; "--short"; "HEAD" ]
if revision.code = 0 && revision.stdout.Trim() <> "" then
    addGlobal "revision" (revision.stdout.Trim())
else
    addGlobal "revision" "unknown"

// 章节数从 content/ 里数出来（文件名以两位序号开头），不在模板里写死。
let chapters =
    [ "*.md"; "*.djot" ]
    |> List.collect (fun pattern ->
        Directory.GetFiles(Path.Combine(__projectRoot, "content"), pattern) |> List.ofArray)
    |> List.filter (fun file ->
        let name = Path.GetFileName file
        name.Length > 2 && Char.IsDigit name.[0] && Char.IsDigit name.[1])

addGlobal "chapterCount" chapters.Length
