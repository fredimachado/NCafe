<script setup lang="ts">
import { computed } from 'vue'
import { withBase } from 'vitepress'
import { locales } from '../locales'

// The flag of the language with this menu label. VitePress's language links carry only the label, not the key.
const props = defineProps<{ label: string }>()
const flag = computed(() => Object.values(locales).find((locale) => locale.label === props.label)?.flag)
</script>

<template>
  <img v-if="flag" class="language-flag" :src="withBase(flag)" alt="" width="21" height="15" />
</template>

<style scoped>
.language-flag {
  display: inline-block;
  width: 21px;
  height: 15px;
  margin-right: 8px;
  border-radius: 2px;
  object-fit: cover;
  vertical-align: -2px;
  box-shadow: 0 0 0 1px var(--vp-c-divider);
}
</style>
