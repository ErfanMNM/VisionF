export const normalize = value => String(value).normalize('NFD').replace(/[\u0300-\u036f]/g, '').replace(/[đĐ]/g,'d').toLocaleLowerCase('vi').replace(/\s+/g,' ').trim();
export function searchArticles(articles, query) {
  const q=normalize(query), terms=q.split(' ').filter(Boolean);
  if(!terms.length) return [];
  return articles.map(a=>{
    const title=normalize(a.title), summary=normalize(a.summary), keywords=normalize((a.keywords||[]).join(' ')), all=normalize([a.title,a.summary,a.category,(a.keywords||[]).join(' '),a.text].join(' '));
    if(!terms.every(t=>all.includes(t))) return null;
    const score=(title.includes(q)?40:0)+terms.reduce((sum,t)=>sum+(title.includes(t)?10:0)+(keywords.includes(t)?6:0)+(summary.includes(t)?3:0),0);
    return {...a,score};
  }).filter(Boolean).sort((a,b)=>b.score-a.score||a.title.localeCompare(b.title,'vi'));
}
