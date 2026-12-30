// Reads the conditions of a workflow as GitHub does, so that a test can say which jobs run.

// The part of GitHub's expression syntax the workflows use: contexts, strings, ==, !=, !, &&,
// || and always(). Strings compare without case, as GitHub compares them. Any other function
// without arguments, such as cancelled(), is answered from `functions`, and one that is not
// there fails rather than passes.
export const evaluate = (expression, context, functions = {}) => {
    const tokens = expression.match(/'(?:[^']|'')*'|[A-Za-z_][\w.-]*\(\)|[A-Za-z_][\w.-]*|==|!=|&&|\|\||[!()]/g) ?? [];
    const answers = { "always()": true, ...functions };
    let at = 0;
    const primary = () => {
        const token = tokens[at++];
        if (token === "(") {
            const inner = or();
            if (tokens[at++] !== ")") throw new Error(`no closing parenthesis in ${expression}`);
            return inner;
        }
        if (token === "!") return !primary();
        if (Object.hasOwn(answers, token ?? "")) return answers[token];
        if (token?.startsWith("'")) return token.slice(1, -1).replaceAll("''", "'");
        if (token === undefined || token.endsWith("()")) throw new Error(`cannot read ${token} in ${expression}`);
        return token.split(".").reduce((object, key) => object?.[key], context) ?? null;
    };
    const comparison = () => {
        let left = primary();
        while (tokens[at] === "==" || tokens[at] === "!=") {
            const operator = tokens[at++];
            const right = primary();
            const same = typeof left === "string" && typeof right === "string"
                ? left.toLowerCase() === right.toLowerCase()
                : left === right;
            left = operator === "==" ? same : !same;
        }
        return left;
    };
    const and = () => {
        let left = comparison();
        while (tokens[at] === "&&") {
            at++;
            const right = comparison();
            left = left && right;
        }
        return left;
    };
    const or = () => {
        let left = and();
        while (tokens[at] === "||") {
            at++;
            const right = and();
            left = left || right;
        }
        return left;
    };
    const result = or();
    if (at !== tokens.length) throw new Error(`cannot read ${expression}`);
    return result;
};

export const unwrap = (expression) => expression.trim().replace(/^\$\{\{([\s\S]*)\}\}$/, "$1");
