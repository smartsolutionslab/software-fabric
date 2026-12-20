<script setup lang="ts">
import { ChevronDown } from '@lucide/vue';
import type { HTMLAttributes } from 'vue';
import { cn } from '@/lib/utils';

// shadcn-vue names the file in one word; lint wants a component's name in two. Its attributes (an id, aria-*) belong
// to the select, not to the wrapper that holds its icon.
defineOptions({ name: 'UiNativeSelect', inheritAttrs: false });

const props = defineProps<{ class?: HTMLAttributes['class'] }>();

const model = defineModel<string>();
</script>

<template>
  <div data-slot="native-select-wrapper" class="group/native-select relative w-fit has-[select:disabled]:opacity-50">
    <select
      v-bind="$attrs"
      v-model="model"
      data-slot="native-select"
      :class="
        cn(
          'h-9 w-full min-w-0 appearance-none rounded-md border border-input bg-transparent px-3 py-2 pr-9 text-sm shadow-xs motion-safe:transition-[color,box-shadow] outline-none disabled:pointer-events-none disabled:cursor-not-allowed dark:bg-input/30',
          'focus-visible:border-ring focus-visible:ring-[3px] focus-visible:ring-ring/50',
          'aria-invalid:border-destructive aria-invalid:ring-destructive/20 dark:aria-invalid:ring-destructive/40',
          props.class,
        )
      "
    >
      <slot />
    </select>
    <ChevronDown
      aria-hidden="true"
      data-slot="native-select-icon"
      class="pointer-events-none absolute top-1/2 right-3.5 size-4 -translate-y-1/2 text-muted-foreground opacity-50 select-none"
    />
  </div>
</template>
