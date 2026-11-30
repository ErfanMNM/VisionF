import test from 'node:test';
import assert from 'node:assert/strict';
import { readFile } from 'node:fs/promises';
import { normalize, searchArticles } from '../assets/search.mjs';
const index = JSON.parse(await readFile(new URL('../dist/assets/search-index.json', import.meta.url)));
test('Vietnamese accents and đ match the same operational results', () => {
  for (const [accent,plain] of [['bộ đếm','bo dem'],['đăng nhập','dang nhap'],['gửi lỗi','gui loi'],['sản xuất','san xuat']]) {
    assert.equal(normalize(accent),plain);
    assert.ok(searchArticles(index,accent).length, `No results for ${accent}`);
    assert.deepEqual(searchArticles(index,accent).map(a=>a.id),searchArticles(index,plain).map(a=>a.id));
  }
});
test('empty, whitespace and nonsense do not return arbitrary articles', () => {
  for(const q of ['', '   ', 'zzzxxyy123-no-such-topic']) assert.deepEqual(searchArticles(index,q),[]);
});
test('AND terms narrow results while title matches rank before body', () => {
  const found=searchArticles([{id:'body',title:'Khác',text:'bộ đếm PLC'}, {id:'title',title:'Bộ đếm PLC',text:''},{id:'partial',title:'PLC'}],'bo dem plc');
  assert.deepEqual(found.map(a=>a.id),['title','body']);
});
