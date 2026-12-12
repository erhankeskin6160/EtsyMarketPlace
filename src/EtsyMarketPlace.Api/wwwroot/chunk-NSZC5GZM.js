function a(n){if(!n?.trim())return"";let i=n.replace(/\r\n?/g,`
`).split(`
`).map(t=>t.replace(/[\t ]+/g," ").trim()),r=[],o=[],l=[],c=()=>{o.length!==0&&(r.push(...h(o.join(" "))),o=[])},s=()=>{l.length!==0&&(r.push(l.join(`
`)),l=[])};for(let t of i)t?f(t)?(c(),l.push(t)):g(t)?(c(),s(),r.push(t)):(s(),o.push(t)):(c(),s());return c(),s(),r.join(`

`)}function f(n){return/^(?:[-*]\s+|•\s*|[✔✅☑️]\s*|\d+[.)]\s+)/u.test(n)}function g(n){return/^(?:#{1,6}\s|━{3,}|[✨🌟📏📦📥💬]\s)/u.test(n)||n.endsWith(":")}function h(n){let i=[],r=0;for(let s=0;s<n.length;s++){let t=n[s];if(!".!?".includes(t)||t==="."&&/\d/.test(n[s-1]||"")&&/\d/.test(n[s+1]||"")||/[.!?]/.test(n[s+1]||""))continue;let e=s+1;for(;/[\"'”’)}\]]/.test(n[e]||"");)e++;if(e<n.length&&!/\s/.test(n[e]))continue;let u=n.slice(r,e).trim();if(!/(?:^|\s)(?:Mr|Mrs|Ms|Dr|Prof|St|Jr|Sr|vs|etc|e\.g|i\.e|U\.S)\.$/i.test(u)){for(u&&i.push(u);e<n.length&&/\s/.test(n[e]);)e++;r=e,s=e-1}}let o=n.slice(r).trim();if(o&&i.push(o),i.length<2)return[n];let l=i.length===2?1:2,c=[];for(let s=0;s<i.length;s+=l)c.push(i.slice(s,s+l).join(" "));return c}export{a};
