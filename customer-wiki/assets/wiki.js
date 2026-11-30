import { searchArticles } from './search.mjs';
document.documentElement.classList.add('js');
const input=document.querySelector('#site-search'), form=document.querySelector('.search-form'), panel=document.querySelector('#search-results'), announcement=document.querySelector('#search-announcement'), full=document.querySelector('#full-search-results');
const escape=s=>String(s).replace(/[&<>"']/g,c=>({'&':'&amp;','<':'&lt;','>':'&gt;','"':'&quot;',"'":'&#39;'}[c]));
let index, indexPromise, requestId=0;
const loadIndex=()=>indexPromise ||= fetch('/assets/search-index.json').then(r=>{if(!r.ok)throw Error('index');return r.json();}).then(data=>index=data).catch(e=>{indexPromise=null;throw e;});
const closeSearch=()=>{panel.hidden=true;input.setAttribute('aria-expanded','false');};
function resultRows(found){return found.map(a=>`<a class="search-result" href="/bai-viet/${a.id}/"><span>${escape(a.category)}</span><strong>${escape(a.title)}</strong><p>${escape(a.summary)}</p></a>`).join('');}
async function updateSearch(){
  const current=++requestId,q=input.value.trim();
  if(!q){
    closeSearch();
    if(full){
      const url=new URL(location);url.searchParams.delete('q');history.replaceState(null,'',url);
      try{const data=await loadIndex();if(current===requestId)full.innerHTML='<h2>Tất cả hướng dẫn</h2>'+resultRows(data);}
      catch{if(current===requestId)full.innerHTML='<div class="callout warning">Chưa tải được dữ liệu tìm kiếm. Hãy thử lại hoặc mở bài từ mục lục.</div>';}
    }
    return;
  }
  panel.hidden=false;input.setAttribute('aria-expanded','true');panel.innerHTML='<p class="search-message">Đang tìm trong tài liệu…</p>';
  try{
    const data=await loadIndex();if(current!==requestId)return;
    const found=searchArticles(data,q), message=found.length?`${found.length} hướng dẫn phù hợp`:'Không tìm thấy hướng dẫn';
    announcement.textContent=message;
    panel.innerHTML=`<p class="search-message">${message}</p>${found.length?resultRows(found.slice(0,6)):'<p class="search-empty">Thử từ ngắn hơn như “PO”, “PLC”, “gửi lỗi” hoặc bỏ bớt từ.</p>'}<a class="all-results" href="/tim-kiem/?q=${encodeURIComponent(q)}">Xem trang kết quả đầy đủ</a>`;
    if(full){full.innerHTML=`<h2>${message}</h2><p class="search-query">Từ khóa: ${escape(q)}</p>${found.length?resultRows(found):'<div class="callout"><strong>Thử cách tìm khác</strong><p>Dùng tên thao tác, thiết bị hoặc trạng thái. Ví dụ: “bộ đếm”, “ma trung”, “Checkee”.</p></div>'}`;const url=new URL(location);url.searchParams.set('q',q);history.replaceState(null,'',url);}
  }catch{panel.innerHTML='<p class="search-message">Chưa tải được dữ liệu tìm kiếm.</p><p class="search-empty">Kiểm tra kết nối rồi nhập lại từ khóa. Bạn vẫn có thể mở bài trong mục lục.</p>';if(full)full.innerHTML='<div class="callout warning">Chưa tải được dữ liệu tìm kiếm. Hãy thử lại hoặc mở bài từ mục lục.</div>';}
}
input.addEventListener('input',updateSearch);
input.addEventListener('focus',()=>{loadIndex().catch(()=>{});if(input.value.trim())updateSearch();});
input.addEventListener('keydown',e=>{if(e.key==='ArrowDown'&&!panel.hidden){e.preventDefault();panel.querySelector('a')?.focus();}if(e.key==='Escape'){closeSearch();input.focus();}});
panel.addEventListener('keydown',e=>{const links=[...panel.querySelectorAll('a')],i=links.indexOf(document.activeElement);if(e.key==='ArrowDown'||e.key==='ArrowUp'){e.preventDefault();const next=i+(e.key==='ArrowDown'?1:-1);if(next<0)input.focus();else links[Math.min(next,links.length-1)]?.focus();}if(e.key==='Escape'){e.preventDefault();closeSearch();input.focus();}});
document.addEventListener('click',e=>{if(!form.contains(e.target))closeSearch();});
form.addEventListener('focusout',()=>{setTimeout(()=>{if(!form.contains(document.activeElement))closeSearch();},0);});
form.addEventListener('submit',e=>{if(full){e.preventDefault();updateSearch().then(closeSearch);}});
const menu=document.querySelector('.menu-toggle'),nav=document.querySelector('.guide-nav');
const closeMenu=()=>{menu.setAttribute('aria-expanded','false');nav.classList.remove('is-open');};
menu.addEventListener('click',()=>{const open=menu.getAttribute('aria-expanded')!=='true';menu.setAttribute('aria-expanded',String(open));nav.classList.toggle('is-open',open);});
nav.addEventListener('click',e=>{if(e.target.closest('a'))closeMenu();});
document.addEventListener('keydown',e=>{const editable=e.target.matches('input,textarea,select,[contenteditable="true"]');if((e.ctrlKey||e.metaKey)&&e.key.toLowerCase()==='k'||e.key==='/'&&!editable){e.preventDefault();input.focus();input.select();}if(e.key==='Escape'&&menu.getAttribute('aria-expanded')==='true'){closeMenu();menu.focus();}});
const sections=[...document.querySelectorAll('main section[id]')];
if('IntersectionObserver'in window){const observer=new IntersectionObserver(entries=>{for(const entry of entries)if(entry.isIntersecting){document.querySelectorAll('.page-toc a').forEach(a=>a.classList.toggle('current',a.hash===`#${entry.target.id}`));}},{rootMargin:'-12% 0px -65% 0px'});sections.forEach(s=>observer.observe(s));}
const initialQuery=new URLSearchParams(location.search).get('q');
if(full&&initialQuery){input.value=initialQuery;updateSearch().then(closeSearch);}
