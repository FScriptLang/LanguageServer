namespace FScript.LanguageServer

open System
open System.IO
open System.Text.Json.Nodes
open System.Text.RegularExpressions
open FScript.Language
open FScript.Runtime
open FScript.CSharpInterop

module LspClr =
    open LspModel
#if !CLR_IMPORTS
    // Remove this adapter once the released engine supports CLR imports.
    type Snapshot =
        { Registration: ExtensionRegistration
          NativeTypes: (string * System.Type) list
          Program: Program }
    let prepare (uri:string) path source (_: Collections.Generic.HashSet<string>) =
        let program,labels =
            if uri.StartsWith("file://",StringComparison.OrdinalIgnoreCase) then
                InteropServices.parseProgramWithRecordFieldLabels path source
            else Parser.parseProgramWithRecordFieldLabels (Some path) source
        { Registration = LspRuntimeExterns.forSourcePath path; NativeTypes = []; Program = program }, labels, Map.empty<string,string>
    let aliases _ _ : ClrAlias list = []
    let aliasAt _ _ _ : (ClrAlias * Span) option = None
    let recover _ (text:string) _ = if text.TrimEnd().EndsWith(".",StringComparison.Ordinal) then text.TrimEnd().TrimEnd('.') else text
    let completion _ _ _ : JsonArray option = None
    let hover _ _ _ : string option = None
    let signatureHelp _ _ _ : JsonObject option = None
#else
    open DotNetImports

    // Keep alias tokens even when the following statement is incomplete.
    let aliases path (text: string) =
        if not (text.Contains("import")) then [] else
        let tokens =
            try Lexer.tokenizeWithSourceName (Some path) text |> List.toArray
            with ParseException e ->
                // An unfinished string in a later call must not hide earlier imports.
                let previous = text.Split('\n') |> Seq.truncate (max 0 (e.Span.Start.Line-1)) |> String.concat "\n"
                try Lexer.tokenizeWithSourceName (Some path) previous |> List.toArray
                with ParseException _ -> [||]
        [ for i in 0 .. tokens.Length-4 do
            match tokens[i].Kind,tokens[i+1].Kind,tokens[i+2].Kind with
            | Import, Ident ("dotnet" | "nuget" as scheme), Cons ->
                let mutable j = i+3
                let parts = ResizeArray<string>()
                while j < tokens.Length && (match tokens[j].Kind with Ident name -> parts.Add name; true | Dot -> true | _ -> false) do
                    j <- j+1
                if j+1 < tokens.Length then
                    match tokens[j].Kind, tokens[j+1].Kind with
                    | As,Ident alias ->
                        let references =
                            [ for k in j+2 .. tokens.Length-2 do
                                if tokens[k].Kind = Ident alias && tokens[k+1].Kind = Dot &&
                                   tokens[k-1].Kind <> Dot && tokens[k-1].Kind <> Cons then
                                    yield tokens[k].Span ]
                        yield { Alias = alias; Library = scheme = "nuget"; Namespace = String.concat "." parts
                                Declaration = tokens[j+1].Span; References = references }
                    | _ -> ()
            | _ -> () ]

    let prepare (uri: string) path source (dependencies: Collections.Generic.HashSet<string>) =
        let registration = LspRuntimeExterns.forSourcePath path
        let root = if uri.StartsWith("file://",StringComparison.OrdinalIgnoreCase) then Some(Path.GetDirectoryName(Path.GetFullPath path) |> nonNull) else None
        let resolve file =
            dependencies.Add file |> ignore
            documents.Values |> Seq.tryFind (fun d -> d.SourcePath = file)
            |> Option.map _.Text
            |> Option.orElseWith (fun () -> if File.Exists file then Some(File.ReadAllText file) else None)
        let prelude = InteropServices.lspEnvironmentPreludeProgram
        try prepareDocument (LspRuntimeExterns.libraries()) registration prelude root path source resolve
        with TypeException e when e.Message.Contains("Unknown NuGet namespace") ->
            match LspRuntimeExterns.libraryError() with
            | Some reason -> raise (TypeException { e with Message = reason })
            | None -> reraise()

    // Keep an explicit type application attached to its qualified name.
    // The engine parses and validates the captured type arguments.
    let private typeArgs = @"<[\w., <>\[\]]+>"
    let private wordPattern = @"[\w.]+(?:" + typeArgs + @"[\w.]*)?"

    let recover (aliases: ClrAlias list) (text: string) error =
        let lines = text.Split('\n')
        let line =
            match error with
            | ParseException e -> e.Span.Start.Line
            | TypeException e -> e.Span.Start.Line
            | _ -> lines.Length
        // A trailing dot can make the parser point to the following token.
        let candidate i =
            if i < 0 || i >= lines.Length then None else
            let trimmed = lines[i].TrimEnd()
            let m = Regex.Match(trimmed, @"(" + wordPattern + @")\.(\w*)$|(" + wordPattern + @")\s*\([^()]*$")
            let index = Regex.Match(trimmed, @"(?<=\w)\[[^\]]*$|(?<=\])\.\w*$")
            if index.Success then
                lines[i] <- trimmed.Substring(0,index.Index)
                Some(String.concat "\n" lines)
            elif not m.Success then None else
            let qualifier = if m.Groups[1].Success then m.Groups[1].Value else m.Groups[3].Value
            let receiver =
                if aliases |> List.exists (fun a -> qualifier.Split('.')[0] = a.Alias) then "()"
                elif m.Groups[1].Success then qualifier
                else qualifier.Substring(0,max 0 (qualifier.LastIndexOf('.')))
            if receiver = "" then None else
            lines[i] <- trimmed.Substring(0,m.Index) + receiver
            Some(String.concat "\n" lines)
        [line-1;line-2] |> List.tryPick candidate |> Option.defaultValue text

    let aliasAt (doc: DocumentState) line character =
        let contains (s: Span) =
            s.Start.Line = line+1 && s.Start.Column <= character+1 && character+1 <= s.End.Column
        doc.ClrAliases |> List.tryPick (fun a ->
            a.Declaration::a.References |> List.tryFind contains |> Option.map (fun s -> a,s))

    let private catalog = LspRuntimeExterns.editorCatalog
    let private alias (doc: DocumentState) name = doc.ClrAliases |> List.tryFind (fun a -> a.Alias = name)
    let private allowed (doc:DocumentState) = HostInterop.allows doc.Permissions HostPermissions.Native
    let private permitted (doc:DocumentState) (members: MemberDescription list) =
        if HostInterop.allows doc.Permissions HostPermissions.Threading then members
        else
            let rec asyncResult = function TFun(_,result) -> asyncResult result | TTask _ -> true | _ -> false
            members |> List.filter (fun m -> not (asyncResult m.Signature))

    let private closedMembers (doc:DocumentState) source =
        let aliases = doc.ClrAliases |> List.map (fun a -> a.Alias,a.Library,a.Namespace)
        (catalog()).ClosedStatic aliases source

    let private indexers (doc:DocumentState) line column =
        if not (allowed doc) then [] else
        doc.ReceiverTypes.TryFind (Span.posInFile doc.SourcePath (line+1) (column+1))
        |> Option.map ((catalog()).Indexers doc.NativeTypes) |> Option.defaultValue []
        |> permitted doc

    let private members (doc: DocumentState) line dot (qualifier: string) =
        if (doc.ClrAliases.IsEmpty && doc.NativeTypes.IsEmpty) || not (allowed doc) then [] else
        let parts = qualifier.Split('.')
        match alias doc parts[0] with
        | Some _ when qualifier.EndsWith(">",StringComparison.Ordinal) ->
            closedMembers doc qualifier |> List.filter (fun m -> m.Method |> Option.exists (fun methodInfo -> not methodInfo.IsConstructor))
        | Some a when parts.Length = 2 ->
            (catalog()).Static a.Library a.Namespace parts[1] |> List.filter (fun m -> m.Name <> parts[1])
        | _ ->
            let system = doc.ClrAliases |> List.exists (fun a -> not a.Library && a.Namespace = "System")
            doc.ReceiverTypes.TryFind (Span.posInFile doc.SourcePath (line+1) (dot+1))
            |> Option.map ((catalog()).Instance system doc.NativeTypes) |> Option.defaultValue []
        |> permitted doc

    let private lookup doc line start (word: string) =
        let dot = word.LastIndexOf('.')
        if dot < 0 || not (allowed doc) then []
        elif word.EndsWith(">",StringComparison.Ordinal) then
            closedMembers doc word
            |> List.filter (fun m -> m.Method |> Option.exists _.IsConstructor)
            |> permitted doc
        else
        let qualifier,name = word.Substring(0,dot),word.Substring(dot+1)
        let candidates =
            match alias doc qualifier with
            | Some a -> (catalog()).Static a.Library a.Namespace name
            | None -> members doc line (start+dot) qualifier
        candidates |> List.filter (fun m -> m.Name = name) |> permitted doc

    let private signature (m: MemberDescription) =
        let rec render parameters t =
            match parameters,t with
            | (name,optional)::tail,TFun(arg,result) ->
                let label = if optional then "?" + name else name
                label + ": " + Types.typeToString arg + " -> " + render tail result
            | [],TFun(TUnit,result) -> "unit -> " + Types.typeToString result
            | _ -> Types.typeToString t
        let text = render m.Parameters m.Signature
        match m.Method |> Option.bind (fun methodInfo -> Option.ofObj methodInfo.DeclaringType) with
        | Some owner when owner.IsInterface -> text + " (via " + owner.Name.Split('`')[0] + ")"
        | _ -> text

    // Read local documentation only. Never fetch XML links or load an assembly by name.
    let private summaries = Collections.Generic.Dictionary<string,Map<string,string>>()
    let private readDocs path =
        match summaries.TryGetValue path with
        | true,docs -> docs
        | _ ->
            let docs =
                try
                    let settings = Xml.XmlReaderSettings(DtdProcessing=Xml.DtdProcessing.Prohibit,MaxCharactersInDocument=64000000L)
                    use reader = Xml.XmlReader.Create((path:string),settings)
                    let xml = Xml.Linq.XDocument.Load reader
                    xml.Descendants(Xml.Linq.XName.Get "member") |> Seq.choose (fun e ->
                        match e.Attribute(Xml.Linq.XName.Get "name"),e.Element(Xml.Linq.XName.Get "summary") with
                        | null,_ | _,null -> None
                        | key,value -> Some(key.Value,Regex.Replace(value.Value, @"\s+"," ").Trim()))
                    |> Map.ofSeq
                with :? Xml.XmlException | :? IOException | :? UnauthorizedAccessException -> Map.empty
            summaries[path] <- docs
            docs

    let private documentation (m: MemberDescription) =
        m.Method |> Option.bind (fun methodInfo ->
            let owner = methodInfo.DeclaringType |> nonNull
            let path = owner.Assembly.Location
            let adjacent = Path.ChangeExtension(path,".xml")
            let xml =
                if File.Exists adjacent || Path.GetDirectoryName path <> Path.GetDirectoryName typeof<obj>.Assembly.Location then adjacent
                else
                    let runtime = DirectoryInfo(Path.GetDirectoryName(path) |> nonNull)
                    let tfm = $"net{Environment.Version.Major}.0"
                    let assembly = if owner.Assembly = typeof<obj>.Assembly then "System.Runtime" else owner.Assembly.GetName().Name |> nonNull
                    Path.Combine(Path.GetFullPath("../../..",runtime.FullName),"packs","Microsoft.NETCore.App.Ref",runtime.Name,"ref",tfm,assembly+".xml")
            if not (File.Exists xml) then None else
            let name = if m.Property then m.Name elif methodInfo.IsConstructor then "#ctor" else methodInfo.Name
            let prefix = if m.Property then "P:" else "M:"
            let args = methodInfo.GetParameters() |> Array.map (fun p -> (string p.ParameterType.FullName).Replace("&","@"))
            let suffix = if args.Length = 0 then "" else "(" + String.concat "," args + ")"
            (readDocs xml).TryFind(prefix + owner.FullName + "." + name + suffix))

    let private prefixAt doc line character =
        let text = getLineText doc.Text line |> Option.defaultValue ""
        text.Substring(0,Math.Clamp(character,0,text.Length))

    let private namedLabel = @"\(\s*(\w+)\s*:(?!:)"
    let private labelAt = Regex(@"\G" + namedLabel)

    // Mask strings and completed nested expressions before counting arguments.
    // The text and its mask have identical offsets, including UTF-16 pairs.
    let private maskLine (prefix: string) =
        let chars = prefix.ToCharArray()
        let mutable quoted,escaped,comment = false,false,false
        let stack = Collections.Generic.Stack<int>()
        for i in 0 .. chars.Length-1 do
            let c = chars[i]
            if comment then chars[i] <- ' '
            elif quoted then
                chars[i] <- '_'
                if escaped then escaped <- false
                elif c = '\\' then escaped <- true
                elif c = '"' then quoted <- false
            elif c = '"' then
                chars[i] <- '_'
                quoted <- true
            elif c = '/' && i > 0 && chars[i-1] = '/' then
                comment <- true
                chars[i-1] <- ' '
                chars[i] <- ' '
            elif c = '(' || c = '[' || c = '{' then stack.Push i
            elif c = ')' || c = ']' || c = '}' then
                if stack.Count > 0 then
                    let start = stack.Pop()
                    // Keep the label visible for later completions, but hide
                    // calls and other labels inside its value.
                    let label = labelAt.Match(prefix,start)
                    if label.Success then
                        Array.Fill(chars,'_',start+label.Length,i-start-label.Length)
                    else Array.Fill(chars,'_',start,i-start+1)
        String chars,comment

    // While editing a continuation, the closing parenthesis may still be missing.
    let private namedContinuation (doc:DocumentState) line (masked:string) =
        if line <= 0 || not (Regex.IsMatch(masked, @"^\s+\(")) then None else
        let lines = doc.Text.Split('\n')
        let rec collect i tail =
            if i < 0 then None else
            let previous,_ = maskLine lines[i]
            if String.IsNullOrWhiteSpace previous then collect (i-1) tail
            elif Regex.IsMatch(previous, @"^\s*" + namedLabel) then
                collect (i-1) (previous :: tail)
            else Some(i, String.concat " " (previous :: tail))
        collect (line-1) [masked]

    let private callAt (doc:DocumentState) line (prefix: string) =
        if doc.ClrAliases.IsEmpty && doc.NativeTypes.IsEmpty then None else
        let masked,comment = maskLine prefix
        if comment then None else
        let bracket = masked.LastIndexOf('[')
        let getters = if bracket > 0 then indexers doc line bracket else []
        if not getters.IsEmpty then Some("[]",getters,masked.Substring(bracket+1),0) else
        let findCall line (masked:string) =
            let calls = Regex.Matches(masked, @"\w+\.\w+(?:" + typeArgs + @")?(?:\.\w+)*(?=\s|\()")
            calls |> Seq.cast<Match> |> Seq.rev |> Seq.tryPick (fun m ->
                let tail = masked.Substring(m.Index+m.Length)
                if tail.Contains("|>") then None else
                match lookup doc line m.Index m.Value with
                | [] -> None
                | choices ->
                    let piped = Regex.IsMatch(masked.Substring(0,m.Index), @"\|>\s*$")
                    Some(m.Value,choices,tail,if piped then 1 else 0))
        match findCall line masked with
        | Some call -> Some call
        | None -> namedContinuation doc line masked |> Option.bind (fun (start,text) -> findCall start text)

    let private item (name:string) (kind:int) (detail:string) =
        let o = JsonObject()
        o["label"] <- JsonValue.Create name
        o["kind"] <- JsonValue.Create kind
        o["detail"] <- JsonValue.Create detail
        o

    let completion doc line character =
        let prefix = prefixAt doc line character
        let ns = Regex.Match(prefix, @"^\s*import\s+(dotnet|nuget)\s*::\s*([\w.]*)$")
        let word = Regex.Match(prefix, wordPattern + "$").Value
        let dot = word.LastIndexOf('.')
        let named = Regex.Match(prefix, @"\(\s*(\w*)$")
        let items = JsonArray()
        if ns.Success && allowed doc then
            let value = ns.Groups[2].Value
            let start = value.LastIndexOf('.')+1
            for name in (catalog()).Namespaces (ns.Groups[1].Value = "nuget") do
                if name.StartsWith(value,StringComparison.OrdinalIgnoreCase) then
                    items.Add(item (name.Substring start) 9 name)
            Some items
        elif doc.ClrAliases.IsEmpty && doc.NativeTypes.IsEmpty then None
        elif named.Success then
            match callAt doc line prefix with
            | None -> None
            | Some(_,choices,tail,piped) ->
                let already = Regex.Matches(tail,namedLabel) |> Seq.cast<Match> |> Seq.map (fun m -> m.Groups[1].Value) |> Set.ofSeq
                let group = tail.IndexOf('(')
                let positional = if group <= 0 then 0 else Regex.Matches(tail.Substring(0,group), @"\S+").Count
                let remaining (m:MemberDescription) = m.Parameters |> List.skip (min (positional+piped) m.Parameters.Length)
                for name,optional in choices |> List.collect remaining |> List.distinctBy fst do
                    if not (already.Contains name) && name.StartsWith(named.Groups[1].Value,StringComparison.OrdinalIgnoreCase) then
                        let o = item name 5 (if optional then "optional parameter" else "parameter")
                        o["insertText"] <- JsonValue.Create(name+": ")
                        items.Add o
                if items.Count = 0 then None else Some items
        elif dot < 0 || not (allowed doc) then None
        else
            let q,partial = word.Substring(0,dot),word.Substring(dot+1)
            let matches (name:string) = name.StartsWith(partial,StringComparison.OrdinalIgnoreCase)
            match alias doc q with
            | Some a ->
                for t in (catalog()).Types a.Library a.Namespace do
                    if matches t then items.Add(item t 7 (a.Namespace+"."+t))
                Some items
            | None ->
                let candidates = members doc line (character-partial.Length-1) q
                for name,overloads in candidates |> List.groupBy _.Name do
                    if matches name then
                        let detail = overloads |> List.map signature |> List.distinct |> String.concat "\n"
                        items.Add(item name (if overloads.Head.Property then 10 else 2) detail)
                if candidates.IsEmpty then None else Some items

    let hover doc line character =
        match aliasAt doc line character with
        | Some(a,_) -> Some(sprintf "`import %s::%s as %s`" (if a.Library then "nuget" else "dotnet") a.Namespace a.Alias)
        | None when doc.ClrAliases.IsEmpty && doc.NativeTypes.IsEmpty -> None
        | None ->
            let before = prefixAt doc line character
            let text = getLineText doc.Text line |> Option.defaultValue ""
            let first = Regex.Match(before,wordPattern + "$").Index
            let word = text.Substring(first,before.Length-first) + Regex.Match(text.Substring(before.Length),@"^\w*(?:" + typeArgs + ")?").Value
            let word,choices =
                if character < text.Length && text[character] = '[' then "[]",indexers doc line character
                else word,lookup doc line first word
            match choices with
            | [] ->
                match word.Split('.') with
                | [|q;t|] when allowed doc ->
                    alias doc q |> Option.bind (fun a ->
                        if List.contains t ((catalog()).Types a.Library a.Namespace) then Some($"`{a.Namespace}.{t}`") else None)
                | _ -> None
            | choices ->
                let lines = choices |> List.map (fun m -> word+" : "+signature m) |> List.distinct |> String.concat "\n"
                let summary = choices |> List.tryPick documentation |> Option.defaultValue ""
                Some ("```fscript\n"+lines+"\n```\n"+summary)

    let signatureHelp doc line character =
        callAt doc line (prefixAt doc line character)
        |> Option.map (fun (word,choices,tail,piped) ->
            let result = JsonObject()
            let signatures = JsonArray()
            let active = Regex.Match(tail,(namedLabel + @"[^()]*$"))
            let index (m: MemberDescription) =
                if active.Success then m.Parameters |> List.tryFindIndex (fun (n,_) -> n = active.Groups[1].Value) |> Option.defaultValue 0
                else
                    let group = tail.IndexOf('(')
                    if group < 0 then Regex.Matches(tail, @"\S+\s+").Count
                    else
                        let supplied = piped + Regex.Matches(tail.Substring(0,group), @"\S+").Count
                        let named = Regex.Matches(tail,namedLabel) |> Seq.cast<Match> |> Seq.map (fun v -> v.Groups[1].Value) |> Set.ofSeq
                        m.Parameters |> List.indexed
                        |> List.tryFindIndex (fun (i,(n,_)) -> i >= supplied && not (named.Contains n))
                        |> Option.defaultValue supplied
            let best =
                choices |> List.tryFindIndex (fun m ->
                    if active.Success then m.Parameters |> List.exists (fun (name,_) -> name = active.Groups[1].Value)
                    else index m < m.Parameters.Length)
                |> Option.defaultValue 0
            for m in choices do
                let s = JsonObject()
                s["label"] <- JsonValue.Create(word+" : "+signature m)
                let parameters = JsonArray()
                for name,_ in m.Parameters do
                    let p = JsonObject()
                    p["label"] <- JsonValue.Create name
                    parameters.Add p
                s["parameters"] <- parameters
                s["activeParameter"] <- JsonValue.Create(min (index m) (max 0 (parameters.Count-1)))
                documentation m |> Option.iter (fun d -> s["documentation"] <- JsonValue.Create d)
                signatures.Add s
            result["signatures"] <- signatures
            result["activeSignature"] <- JsonValue.Create best
            result["activeParameter"] <- JsonValue.Create(min (index choices[best]) (max 0 (choices[best].Parameters.Length-1)))
            result)
#endif
